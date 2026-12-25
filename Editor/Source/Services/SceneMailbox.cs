using System.Buffers.Binary;
using System.Text.Json;
namespace Gp200.Replica;

// Research transport for the reviewed firmware. No firmware access and
// no automatic replay. Commands 0..10 are the existing Scene Remote mailbox.
internal static class SceneMailbox
{
    // 4 and 5 retain their legacy meanings (disabled, BASE).
    internal static int StatusFor(int scene)=>scene==255?5:scene<4?scene:scene+2;
    internal static int Index(int command)=>command switch{
        >=3 and <=6=>command-3,>=7 and <=10=>command-7,
        >=11 and <=14=>command-7,>=15 and <=18=>command-11,_=>-1};
    internal static bool IsCapture(int command)=>command is >=7 and <=10 or >=15 and <=18;

    static async Task<(int,bool)> UniversalCommand(PresetDocument preset,int command,string evidence)
    {
        await DeviceMidi.OperationGate.WaitAsync();
        try
        {
            int index=Index(command);
            if(index<0)throw new ArgumentOutOfRangeException(nameof(command));
            var state=await Mx42SceneUsb.Read();
            if(state.Slot!=preset.Index||state.Mode!=3)throw new IOException("Preset or mode changed. No command sent.");
            if(!state.Wide&&index<4&&(IsCapture(command)||state.Active!=index))
                return (await Command(preset.Index,preset.GetEffect(10).Code,command,evidence,true),false);
            if(!state.HasScenes)
            {
                if(!IsCapture(command))throw new IOException("Right-click to capture a Scene first.");
                if(!state.HasBase)throw new IOException("Save BASE before initializing Scenes.");
                var first=state.Seed().Capture(index);
                if(Sc10Capacity.WideSize(first)>SceneLayout.Sc10Capacity)throw new IOException("Scene capacity exceeded.");
                EditorAuditLog.SupplementBytes(Path.Combine(Path.GetDirectoryName(evidence)!,"before-scenes.bin"),state.ToBytes());
                var initialized=await Mx42SceneUsb.ApplyBank(first,preset,state);
                return (StatusFor(initialized.Active),false);
            }
            if(!state.Wide&&index==state.Active){
                if(!state.HasBase)throw new IOException("BASE unavailable.");
                await Mx42SceneUsb.Base(state.Revision);
                await Mx42Integration.WaitForIdle();
                var check=await Mx42SceneUsb.Read();
                if(check.Slot!=preset.Index||check.Mode!=3||check.Active!=255||!check.HasScenes)throw new IOException("BASE recall not confirmed.");
                return (5,true);
            }
            if(IsCapture(command))
            {
                if(!state.Wide){
                    var full=await Mx42SceneUsb.Read(true);
                    if(!state.SameBank(full.LegacyShape()))throw new IOException("Scene bank changed before capture.");
                    state=full;
                }
                var captured=state.Capture(index);
                if(Sc10Capacity.WideSize(captured)>SceneLayout.Sc10Capacity)throw new IOException("Scene capacity exceeded. Capture cancelled.");
                EditorAuditLog.SupplementBytes(Path.Combine(Path.GetDirectoryName(evidence)!,"before-scenes.bin"),state.ToBytes());
                var updated=await Mx42SceneUsb.Restore(captured,state.Revision);
                return (StatusFor(updated.Active),false);
            }
            if(index>=4&&!state.Wide)throw new IOException("Right-click to capture this Scene first.");
            int target=index==state.Active?255:index;
            if(target==255&&!state.HasBase)throw new IOException("BASE unavailable.");
            var response=await DeviceSession.Current.Read(ReadQuery.State);
            var global=GlobalSnapshot.Parse(response.Records.Single(r=>r.Type==0x1007).Value);
            if(global.CurrentPreset!=preset.Index)throw new IOException("Preset changed before recall.");
            if(global.MidiInputSource is not (1 or 2)||global.UsbInputChannel is <0 or >16)
                throw new IOException("Enable USB MIDI input and select an input channel or Omni on the GP-200.");
            await ReadOnlyMidi.SelectSceneAsync(target,global.UsbInputChannel==0?1:global.UsbInputChannel);
            await Task.Delay(120);
            await Mx42Integration.WaitForIdle();
            var after=await Mx42SceneUsb.Read();
            if(after.Slot!=preset.Index||after.Mode!=3||after.Active!=target)throw new IOException("CC80 recall not confirmed. No retry sent.");
            return (StatusFor(target),target==255);
        }
        finally{DeviceMidi.OperationGate.Release();}
    }

    // A footswitch can change the selection between toolbar refreshes.
    // Only a left-click can toggle BASE. Capture always keeps its own command.
    internal static async Task<(int Status,bool ReturnedToBase)> ToolbarCommand(PresetDocument preset,int command,string evidence)
    {
        if(Mx42SceneUsb.Universal&&command>=3)return await UniversalCommand(preset,command,evidence);
        int slot=preset.Index;
        uint code=preset.GetEffect(10).Code;
        if(command is <3 or >6||!Mx42Integration.Supports(Mx42Capability.SceneSnapshot|Mx42Capability.SceneBase))
            return (await Command(slot,code,command,evidence),false);

        await DeviceMidi.OperationGate.WaitAsync();
        try
        {
            var state=await Mx42SceneUsb.Read();
            if(state.Slot!=slot||state.Mode!=3)
                throw new IOException("Preset or Scene mode changed. No recall sent.");
            if(state.Active!=command-3)
                return (await Command(slot,code,command,evidence,true),false);
            if(!state.HasBase)
                throw new IOException("BASE is unavailable for this preset configuration.");

            await Mx42SceneUsb.Base(state.Revision);
            await Mx42Integration.WaitForIdle();
            var after=await Mx42SceneUsb.Read();
            if(after.Slot!=slot||after.Mode!=3||after.Active!=255||!after.HasBase||!after.HasScenes)
                throw new IOException("BASE recall was not confirmed. No command was repeated.");
            return (5,true);
        }
        finally{DeviceMidi.OperationGate.Release();}
    }

    internal static async Task<int> Command(int slot,uint volumeCode,int command,string? evidence,bool operationLocked=false,PresetDocument? knownActive=null)
    {
        if(slot is <0 or >255||command is <0 or >10)throw new ArgumentOutOfRangeException();
        if(knownActive!=null&&!operationLocked)throw new InvalidOperationException("Known active context requires the MIDI operation lock.");
        var current=knownActive??await new BankService().ActiveAsync();if(current.Index!=slot)throw new IOException("Active slot changed before Scene command.");
        byte[] value=new byte[12];value[0]=10;value[1]=15;BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(4),volumeCode);BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(8),0x53430000u|((uint)slot<<8)|(uint)command);
        bool Match(WireRecord r)=>r.Type==5&&r.Value.Length==12&&r.Value[0]==10&&r.Value[1]==15&&r.Value[9]==slot&&r.Value[11]==0x53&&r.Value[10] is 0x43 or 0x52&&r.Value[8]<=5;
        if(!operationLocked)await DeviceMidi.OperationGate.WaitAsync();
        try
        {
            if(Mx42SceneUsb.Universal&&command==0)
            {
                var begin=await Mx42Integration.Request(7,0);
                if(begin.Status==0&&begin.Arg0==SceneLayout.WideSize&&begin.Arg1!=0){
                    var head=await Mx42Integration.Request(7,1,begin.Revision,0,begin.Arg1);
                    var p=head.Payload;
                    if(head.Status!=0||head.Revision!=begin.Revision||head.Arg1!=begin.Arg1||head.Arg0!=0||p.Length<40||
                        BitConverter.ToUInt32(p,0)!=SceneLayout.WideMagic||BitConverter.ToUInt32(p,16)!=slot||
                        BitConverter.ToUInt32(p,36)!=begin.Revision||BitConverter.ToUInt32(p,28) is >7 and not 255)
                        throw new IOException("Unconfirmed Scene status.");
                    return BitConverter.ToUInt32(p,20)==3?StatusFor(p[28]):4;
                }
                if(begin.Status!=1)throw new IOException("Scene status unavailable.");
            }
            var response=await DeviceMidi.ExchangeAsync(0x12,[new(0,new byte[4]),new(5,value)],rs=>rs.Any(Match),3000);
            if(evidence!=null)EditorAuditLog.Supplement(evidence,new{slot,command,response});
            if(response.CleanupErrors.Count!=0)throw new IOException("Scene response cleanup failed.");
            return response.Records.Last(Match).Value[8];
        }
        finally{if(!operationLocked)DeviceMidi.OperationGate.Release();}
    }
}
