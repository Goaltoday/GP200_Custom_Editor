using System.Buffers.Binary;
namespace Gp200.Replica;

/// <summary>Exact foreground bank snapshot. A BASE context is independent of bank presence.</summary>
public sealed class Mx42SceneSnapshot
{
    public const int Size=SceneLayout.Size;
    readonly byte[] data;
    internal bool Wide=>data.Length==SceneLayout.WideSize;
    internal int Count=>Wide?8:4;
    internal int AllScenesBytes=>Count*SceneLayout.SceneBytes;
    internal int BaseWords=>SceneLayout.FirstScene+AllScenesBytes;
    internal int LiveWords=>BaseWords+SceneLayout.SceneBytes;
    int LiveBypass=>LiveWords+SceneLayout.BypassInState;
    internal IEnumerable<int> StoredStates=>Enumerable.Range(0,Count).Select(SceneLayout.SceneAt).Append(BaseWords);
    internal IEnumerable<int> AllStates=>StoredStates.Append(LiveWords);
    internal Mx42SceneSnapshot WithPreNone(int slot,int count)=>Changed(p=>{
        p[SceneLayout.Identity+slot]=(byte)count;Put(p,SceneLayout.Keys+4*slot,(uint)count);
    });
    internal Mx42SceneSnapshot Capture(int index)
    {
        if(index<0||index>=8||!HasBase||!HasScenes)throw new InvalidOperationException("Capture A first to initialize the Scene bank.");
        var p=new byte[SceneLayout.WideSize];
        data.AsSpan(0,BaseWords).CopyTo(p);
        for(int i=Count;i<8;i++)Array.Copy(data,BaseWords,p,SceneLayout.SceneAt(i),SceneLayout.SceneBytes);
        Array.Copy(data,BaseWords,p,p.Length-1328,1328);
        Array.Copy(data,LiveWords,p,SceneLayout.SceneAt(index),SceneLayout.SceneBytes);
        Put(p,0,SceneLayout.WideMagic);Put(p,4,2);Put(p,8,(uint)p.Length);Put(p,24,255);Put(p,28,(uint)index);
        Put(p,36,Crc(p));return new(p);
    }
    public uint Revision=>U(SceneLayout.Revision);
    public int Slot=>(int)U(SceneLayout.Slot);
    internal int Ordinal(int slot)=>data[SceneLayout.Identity+slot];
    internal Mx42SceneSnapshot WithEqNone(int slot,int models)=>Changed(p=>{
        p[SceneLayout.Identity+slot]=(byte)models;
        Put(p,SceneLayout.Keys+4*slot,0x06000000u|(uint)models);
    });
    internal uint Key(int slot)=>U(SceneLayout.Keys+4*slot);
    internal ushort Mask(int slot)=>BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(SceneLayout.Ownership+2*slot));
    public int Mode=>(int)U(SceneLayout.Mode);
    public bool HasScenes=>U(SceneLayout.Presence) is 15 or 255;
    public int Active=>(int)U(SceneLayout.Active);
    public bool HasBase=>U(SceneLayout.HasBase)==1;
    uint U(int at)=>BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
    static void Put(byte[] a,int at,uint v)=>BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(at),v);
    public byte[] ToBytes()=>(byte[])data.Clone();
    public Mx42SceneSnapshot(byte[] bytes)
    {
        if(bytes.Length is not (Size or SceneLayout.WideSize))throw new InvalidDataException("Invalid MX42 Scene snapshot size.");data=(byte[])bytes.Clone();
        if(U(SceneLayout.MagicAt)!=(Wide?SceneLayout.WideMagic:SceneLayout.Magic)||U(SceneLayout.VersionAt)!=(Wide?2:SceneLayout.Version)||U(SceneLayout.SizeAt)!=bytes.Length||U(SceneLayout.Revision)!=Crc(data)||U(SceneLayout.Slot)>255||U(SceneLayout.Mode)>3||(Wide?U(24) is not(15 or 255)||!HasBase:U(24) is not(0 or 15))||(U(28)!=255&&U(28)>=(U(24)==255?8:4))||U(SceneLayout.HasBase)>1||data.AsSpan(SceneLayout.Reserved,SceneLayout.ReservedBytes).ContainsAnyExcept((byte)0)||U(SceneLayout.Slot)!=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(SceneLayout.Header)))throw new InvalidDataException("Invalid MX42 Scene snapshot header or CRC.");
        if(!HasScenes&&Active!=255)throw new InvalidDataException("An absent Scene bank cannot have an active Scene.");
        for(int b=0;b<11;b++)if(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(SceneLayout.Ownership+2*b))>0x7fff)throw new InvalidDataException("Invalid Scene ownership mask.");
        foreach(int off in AllStates)if((U(off+SceneLayout.BypassInState)&~0x7ffu)!=0)throw new InvalidDataException("Invalid Scene bypass mask.");
    }
    internal static uint Crc(ReadOnlySpan<byte> p)
    {uint c=uint.MaxValue;for(int i=0;i<p.Length;i++){c^=i>=SceneLayout.Revision&&i<SceneLayout.Revision+sizeof(uint)?(byte)0:p[i];for(int b=0;b<8;b++)c=(c>>1)^((0u-(c&1))&0xedb88320);}return ~c;}
    Mx42SceneSnapshot Changed(Action<byte[]> edit){var p=ToBytes();edit(p);Put(p,SceneLayout.Revision,Crc(p));return new(p);}
    internal Mx42SceneSnapshot WithBaseFromLive()=>Changed(p=>{Array.Copy(p,LiveWords,p,BaseWords,SceneLayout.SceneBytes);Put(p,SceneLayout.HasBase,1);});
    // Legacy files gain a zero (Stereo In OFF / Input L) in all six states.
    // The marker belongs to PRST, outside the Scene-owned mask.
    internal Mx42SceneSnapshot AddStereoInput(int module,int index,uint stamp)=>Changed(p=>{
        int mask=Mask(module);
        int legacy=((1<<index)-1)|(module==10?SceneLayout.ChainMask:0);
        if(mask!=legacy)throw new InvalidDataException("Unexpected legacy input layout.");
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(SceneLayout.Ownership+2*module),(ushort)(mask|(1<<index)));
        foreach(int state in AllStates)
        {
            int offset=state+SceneLayout.BlockWordBytes*module+4*index;
            Put(p,offset,0);
            if(state==BaseWords||state==LiveWords)Put(p,offset+4,stamp);
        }
    });
    internal Mx42SceneSnapshot PrepareRestore(PresetDocument target,Mx42SceneSnapshot current)
    {
        if(current.Slot!=target.Index||!data.AsSpan(SceneLayout.Identity,SceneLayout.IdentityBytes).SequenceEqual(current.data.AsSpan(SceneLayout.Identity,SceneLayout.IdentityBytes)))
            throw new IOException("Active preset or block layout changed during Scene restore.");
        if(Wide)
        {
            if(!Mx42SceneUsb.Universal)throw new NotSupportedException("Eight Scenes require Scenes Universal.");
            var expectedLive=Changed(p=>{
                foreach(var a in target.Expression.Where(a=>a.Module<11&&a.Parameter<15)){
                    int word=target.AssignmentWord(a.Module,a.Parameter,CatalogRuntime.Current);
                    int off=4*(15*a.Module+word);
                    Put(p,LiveWords+off,current.U(current.LiveWords+off));
                }
            });
            if(!expectedLive.SameLive(current)||!current.HasBase||!data.AsSpan(BaseWords,664).SequenceEqual(current.data.AsSpan(current.BaseWords,664)))
                throw new IOException("BASE or LIVE changed. No Scene restore sent.");
            return Changed(bytes=>{
                current.data.AsSpan(12,12).CopyTo(bytes.AsSpan(12));
                current.data.AsSpan(64,2).CopyTo(bytes.AsSpan(64));
                current.data.AsSpan(current.BaseWords).CopyTo(bytes.AsSpan(BaseWords));
            });
        }
        if(Slot==target.Index&&SameLive(current))return this;
        var expected=Changed(bytes=>{
            Put(bytes,SceneLayout.Slot,(uint)target.Index);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(SceneLayout.Header),(ushort)target.Index);
            foreach(var a in target.Expression)
            {
                if(a.Module>=11||a.Parameter>=15)continue;
                int word=target.AssignmentWord(a.Module,a.Parameter,CatalogRuntime.Current);
                if((Mask(a.Module)&(1<<word))==0)continue;
                int offset=LiveWords+4*(15*a.Module+word);
                Put(bytes,offset,current.U(offset));
            }
        });
        if(!expected.SameLive(current))throw new IOException("Active blocks or parameters differ beyond EXP. Scene restore stopped. Check the destination before saving.");
        return expected;
    }
    internal bool SameLive(Mx42SceneSnapshot other)
    {if(U(LiveBypass)!=other.U(other.LiveBypass))return false;for(int m=0;m<11;m++){int mask=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(SceneLayout.Ownership+2*m));for(int p=0;p<15;p++)if((mask&(1<<p))!=0){int off=LiveWords+4*(m*15+p);if(U(off)!=other.U(other.LiveWords+off-LiveWords))return false;}}return true;}
    internal Mx42SceneSnapshot WithLoopRouting(uint pan,uint loop)=>Changed(p=>{
        foreach(int state in new[]{LiveWords,BaseWords}){
            if(state==BaseWords&&!HasBase)continue;
            if((Mask(0)&(1<<13))==0)Put(p,state+13*4,pan);
            if((Mask(1)&(1<<13))==0)Put(p,state+(15+13)*4,loop);
        }
    });
    internal Mx42SceneSnapshot AtBase()=>Changed(p=>{if(!HasBase)throw new InvalidDataException("Saved BASE is unavailable for this topology.");Array.Copy(p,BaseWords,p,LiveWords,SceneLayout.SceneBytes);Put(p,SceneLayout.Active,255);});
    internal Mx42SceneSnapshot LegacyShape()
    {
        if(!Wide)return this;
        var p=new byte[Size];
        data.AsSpan(0,SceneLayout.BaseWords).CopyTo(p);
        Array.Copy(data,BaseWords,p,SceneLayout.BaseWords,1328);
        Put(p,0,SceneLayout.Magic);Put(p,4,1);Put(p,8,Size);Put(p,24,15);Put(p,28,Active<4?(uint)Active:255u);
        Put(p,36,Crc(p));return new(p);
    }
    internal Mx42SceneSnapshot Seed()=>Changed(p=>{
        if(Wide||HasScenes||!HasBase)throw new IOException("Unexpected initial Scene state.");
        Put(p,24,15);Put(p,28,255);
        for(int i=0;i<4;i++)Array.Copy(p,BaseWords,p,SceneLayout.SceneAt(i),664);
    });
    internal Mx42SceneSnapshot WithoutScenes()=>Wide?LegacyShape().WithoutScenes():Changed(p=>{Array.Clear(p,SceneLayout.FirstScene,AllScenesBytes);Put(p,SceneLayout.Presence,0);Put(p,SceneLayout.Active,255);});
    internal Mx42SceneSnapshot WithLive(PresetDocument document,int active)=>Changed(p=>
    {for(int m=0;m<11;m++)for(int i=0;i<15;i++)Put(p,LiveWords+4*(15*m+i),BitConverter.SingleToUInt32Bits(document.GetEffect(m).Parameters[i]));uint on=0;for(int m=0;m<11;m++)if(document.GetEffect(m).Enabled)on|=1u<<m;Put(p,LiveBypass,on);Put(p,SceneLayout.Active,(uint)active);});
    internal Mx42SceneSnapshot WithLocalEdits(PresetDocument before,PresetDocument edited)
    {
        var live=WithLive(edited,Active);
        // A recall is not a capture. Preserve all A-D slots and any original
        // differences between LIVE and BASE outside the edited words.
        if(!HasBase||Active!=255)return live;
        return live.Changed(p=>{
            int offset=BaseWords+SceneLayout.BypassInState;
            uint enabled=U(offset);
            for(int m=0;m<11;m++)
            {
                var a=before.GetEffect(m);var b=edited.GetEffect(m);
                if(a.Enabled!=b.Enabled)enabled=b.Enabled?enabled|(1u<<m):enabled&~(1u<<m);
                for(int i=0;i<15;i++)
                {
                    if((Mask(m)&(1<<i))==0)continue;
                    uint value=BitConverter.SingleToUInt32Bits(b.Parameters[i]);
                    if(value!=BitConverter.SingleToUInt32Bits(a.Parameters[i]))
                        Put(p,BaseWords+60*m+4*i,value);
                }
            }
            Put(p,offset,enabled);
        });
    }
    internal PresetDocument ApplySceneWords(PresetDocument template,int offset)
    {
        // Archive reconstruction, not an interactive setter: preserve every raw
        // unused word/NaN payload. Bundle validation checks owned words separately.
        byte[] bytes=template.ToBytes();uint on=U(offset+SceneLayout.BypassInState);
        foreach(var record in template.Records.Where(r=>r.Type==20))
        {int module=bytes[record.Offset+4];bytes[record.Offset+5]=(on&(1u<<module))!=0?(byte)1:(byte)0;data.AsSpan(offset+60*module,60).CopyTo(bytes.AsSpan(record.Offset+12));
            if(module<=1&&(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(SceneLayout.Ownership+2*module))&(1<<13))==0)
                Put(bytes,record.Offset+64,template.RoutingWord(module));
        }
        uint checksum=0;foreach(byte value in bytes.AsSpan(0,bytes.Length-4))checksum=unchecked(checksum+value);BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(bytes.Length-4),checksum);return new(bytes);
    }
    internal bool SamePersistentBank(Mx42SceneSnapshot other)
    {
        if(Wide!=other.Wide||HasScenes!=other.HasScenes||HasBase!=other.HasBase||!data.AsSpan(SceneLayout.Identity,SceneLayout.IdentityBytes).SequenceEqual(other.data.AsSpan(SceneLayout.Identity,SceneLayout.IdentityBytes)))return false;
        if(HasBase&&!data.AsSpan(BaseWords,SceneLayout.SceneBytes).SequenceEqual(other.data.AsSpan(BaseWords,SceneLayout.SceneBytes)))return false;
        if(!HasScenes)return true;
        for(int a=0;a<Count;a++)for(int m=0;m<11;m++)
        {int mask=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(SceneLayout.Ownership+2*m));for(int p=0;p<15;p++)if((mask&(1<<p))!=0){int off=SceneLayout.SceneAt(a)+4*(m*15+p);if(!data.AsSpan(off,4).SequenceEqual(other.data.AsSpan(off,4)))return false;}}
        for(int a=0;a<Count;a++)if(U(SceneLayout.SceneAt(a)+660)!=other.U(SceneLayout.SceneAt(a)+660))return false;
        return true;
    }
    internal bool SameBank(Mx42SceneSnapshot other,bool live=true)=>Wide?SamePersistentBank(other)&&Active==other.Active&&(!live||SameLive(other)):Wide==other.Wide&&HasScenes==other.HasScenes&&HasBase==other.HasBase&&Active==other.Active&&data.AsSpan(SceneLayout.Identity,SceneLayout.IdentityBytes).SequenceEqual(other.data.AsSpan(SceneLayout.Identity,SceneLayout.IdentityBytes))&&(!HasScenes||data.AsSpan(SceneLayout.FirstScene,AllScenesBytes).SequenceEqual(other.data.AsSpan(SceneLayout.FirstScene,AllScenesBytes)))&&(!HasBase||data.AsSpan(BaseWords,SceneLayout.SceneBytes).SequenceEqual(other.data.AsSpan(BaseWords,SceneLayout.SceneBytes)))&&(!live||SameLive(other));
}

internal static class Mx42SceneUsb
{
    internal static bool Universal=>DeviceSession.Current.EightScenes;
    internal static bool IsUniversal(Mx42Reply r)=>r.Status==0&&r.Payload.Length==20&&
        BinaryPrimitives.ReadUInt32LittleEndian(r.Payload)==SceneLayout.WideMagic&&
        BinaryPrimitives.ReadUInt32LittleEndian(r.Payload.AsSpan(4))==SceneLayout.WideSize&&
        BinaryPrimitives.ReadUInt32LittleEndian(r.Payload.AsSpan(8))==SceneLayout.Sc10Capacity&&
        BinaryPrimitives.ReadUInt32LittleEndian(r.Payload.AsSpan(16))==8;
    internal static async Task<Mx42SceneSnapshot> Read(bool requireWide=false)=>
        await ReadCore(requireWide,false)??throw new IOException("Missing Scene snapshot.");

    // A legacy refusal followed by an unavailable wide bank is ambiguous.
    // Retry only discovery. Transport errors and incomplete snapshots always fail.
    internal static async Task<Mx42SceneSnapshot?> ReadAvailable()
    {
        var result=await ReadCore(false,true);
        if(result!=null)return result;
        await Task.Delay(100);
        return await ReadCore(false,true);
    }
    internal static bool Unavailable(Mx42Reply legacy,Mx42Reply wide)=>
        legacy is {Status:8,Revision:0,Arg0:0,Arg1:0,Payload.Length:0}&&
        wide is {Status:1,Revision:0,Arg0:0,Arg1:0,Payload.Length:0};
    static async Task<Mx42SceneSnapshot?> ReadCore(bool requireWide,bool optional)
    {
        if(!Mx42Integration.Supports(Mx42Capability.SceneSnapshot))throw new NotSupportedException("Firmware does not expose the complete Scene snapshot service.");
        byte service=requireWide?(byte)7:(byte)2;
        if(requireWide&&!Universal)throw new NotSupportedException("Eight Scenes not negotiated.");
        var begin=await Mx42Integration.Request(service,0);
        if(service==2&&begin.Status==8&&Universal)
        {
            var legacy=begin;
            service=7;begin=await Mx42Integration.Request(7,0);
            if(optional&&Unavailable(legacy,begin))return null;
        }
        int size=service==7?SceneLayout.WideSize:SceneLayout.Size;
        Check(begin);if(begin.Arg0!=size||begin.Arg1==0)throw new InvalidDataException("Unexpected Scene snapshot session.");
        var bytes=new byte[size];uint token=begin.Arg1;
        for(int offset=0;offset<bytes.Length;offset+=Mx42Integration.MaxChunk){var r=await Mx42Integration.Request(service,1,begin.Revision,(uint)offset,token);Check(r);if(service==7&&r.Arg1!=token||r.Revision!=begin.Revision||r.Arg0!=offset||r.Payload.Length!=Math.Min(Mx42Integration.MaxChunk,bytes.Length-offset))throw new IOException("Scene snapshot chunk or revision differs; no retry was sent.");r.Payload.CopyTo(bytes,offset);}
        var snapshot=new Mx42SceneSnapshot(bytes);if(snapshot.Revision!=begin.Revision)throw new IOException("Scene snapshot CRC differs from its session.");return snapshot;
    }
    internal static async Task<Mx42SceneSnapshot> Restore(Mx42SceneSnapshot snapshot,uint revision)
    {
        if(!Mx42Integration.Supports(Mx42Capability.SceneRestore))throw new NotSupportedException("Firmware does not expose complete Scene restore.");
        byte service=snapshot.Wide?(byte)7:(byte)2;
        if(snapshot.Wide&&(!Universal||!snapshot.HasScenes||snapshot.Mode!=3||snapshot.ToBytes()[24]!=255))throw new IOException("Invalid eight-Scene restore context.");
        var bytes=snapshot.ToBytes();var begin=await Mx42Integration.Request(service,2,revision,(uint)bytes.Length);Check(begin);uint token=begin.Arg1;if(token==0||snapshot.Wide&&(begin.Arg0!=bytes.Length||begin.Revision!=revision))throw new IOException("Invalid Scene restore session.");
        for(int offset=0;offset<bytes.Length;offset+=Mx42Integration.MaxChunk)
        {
            int length=Math.Min(Mx42Integration.MaxChunk,bytes.Length-offset);
            var ack=await Mx42Integration.Request(service,3,revision,(uint)offset,token,bytes.AsSpan(offset,length).ToArray());
            Check(ack);
            if((ack.Revision!=0&&ack.Revision!=revision)||(ack.Arg0!=0&&ack.Arg0!=offset+length)||(ack.Arg1!=0&&ack.Arg1!=token)||ack.Payload.Length!=0)
                throw new IOException("Unexpected Scene restore cursor or session. No COMMIT sent.");
        }
        Check(await Mx42Integration.Request(service,4,revision,0,token));var actual=await Read();if(snapshot.Slot!=actual.Slot||!snapshot.SameBank(actual))throw new IOException("Scene restore readback differs. No replay or automatic rollback was sent.");return actual;
    }
    internal static async Task<Mx42SceneSnapshot> ApplyBank(Mx42SceneSnapshot source,PresetDocument target,Mx42SceneSnapshot current)
    {
        if(source.Wide&&!current.Wide)
        {
            if(!Universal||current.Mode!=3||target.Index!=current.Slot)throw new IOException("Eight-Scene target not ready.");
            if(!current.HasBase&&!current.HasScenes)current=current.WithBaseFromLive();
            source.PrepareRestore(target,current);
            if(!current.HasScenes)current=await Restore(current.Seed(),current.Revision);
            var full=await Read(true);
            if(!current.SameBank(full.LegacyShape()))throw new IOException("Scene bank changed during initialization.");
            current=full;
        }
        return await Restore(source.PrepareRestore(target,current),current.Revision);
    }
    internal static async Task Base(uint revision)
    {if(!Mx42Integration.Supports(Mx42Capability.SceneBase))throw new NotSupportedException("Firmware does not expose explicit BASE recall.");Check(await Mx42Integration.Request(2,5,revision));}
    static void Check(Mx42Reply r){if(r.Status!=0)throw new IOException($"MX42 Scene service rejected the operation ({r.Status}). No automatic retry was sent.");}
}
