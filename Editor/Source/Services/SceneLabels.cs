namespace Gp200.Replica;

internal sealed record SceneLabels(int Slot,uint Generation,int Count,uint Revision,byte[] Ids)
{
    internal static readonly string[] Words=["Default","Clean","Crunch","Drive","Lead","Rhythm","Worship","Ambient","High Gain","Boost","Acoustic","Dotted","Swell","Intro","Verse","Chorus","Bridge","Outro","Dry","PreChor","Distortion","Fuzz","Octave","Build Up","Drop","Wah","Phaser","Shimmer","Delay","Pad","Reverb","Tremolo"];
    internal static bool Supported=>DeviceSession.Current.NamesSupported==true;
    internal static void Validate(byte[] ids,int count)
    {
        if(count is not (0 or 4 or 8)||ids.Length!=8||ids.Any(v=>v>=Words.Length)||ids.Skip(count).Any(v=>v!=0))
            throw new InvalidDataException("Invalid Scene name IDs.");
    }
    internal static SceneLabels Parse(Mx42Reply r)
    {
        var p=r.Payload;
        if(r.Status!=0||r.Arg0!=0||r.Arg1!=0||p.Length!=24||!p.AsSpan(0,4).SequenceEqual("SN01"u8)
            ||BitConverter.ToUInt32(p,4)>255||Crc32.Compute(p)!=r.Revision)
            throw new IOException($"Scene Names unavailable or changed ({r.Status}). Refresh the preset before continuing.");
        int count=BitConverter.ToInt32(p,12);
        Validate(p[16..],count);
        return new(BitConverter.ToInt32(p,4),BitConverter.ToUInt32(p,8),count,r.Revision,p[16..]);
    }
    internal static async Task Discover()
    {
        var reply=await Mx42Integration.Request(7,8);
        if(reply.Status==2&&reply.Payload.Length==0){DeviceSession.Current.NamesSupported=false;return;}
        _=Parse(reply);
        DeviceSession.Current.NamesSupported=true;
    }
    internal static async Task<SceneLabels> Read()=>Parse(await Mx42Integration.Request(7,8));
    internal async Task<SceneLabels> Set(byte[] ids)
    {
        if(!Supported||Count==0)throw new NotSupportedException("No editable Scene bank.");
        Validate(ids,Count);
        void Check(SceneLabels value)
        {
            if(value.Slot!=Slot||value.Generation!=Generation||value.Count!=Count||!value.Ids.SequenceEqual(ids))
                throw new IOException("Scene names changed. Refresh before continuing. No retry sent.");
        }
        if(!Ids.SequenceEqual(ids))
            Check(Parse(await Mx42Integration.Request(7,9,Revision,(uint)Slot,(uint)Count,ids)));
        var fresh=await Read();Check(fresh);return fresh;
    }
    internal static async Task<SceneLabels?> ForBank(Mx42SceneSnapshot bank)
    {
        if(!bank.HasScenes)return null;
        if(Mx42SceneUsb.Universal&&DeviceSession.Current.NamesSupported==null)
            throw new IOException("Scene Names discovery incomplete. Reconnect before transferring Scenes.");
        if(!Supported)return null;
        var names=await Read();
        if(names.Slot!=bank.Slot||names.Count!=(bank.Wide?8:4)||names.Generation!=BitConverter.ToUInt32(bank.ToBytes(),12))
            throw new IOException("Scene bank changed or unavailable. Read the active preset again.");
        return names;
    }
    internal static async Task Restore(Mx42SceneSnapshot bank,byte[]? ids,bool verifyOnly=false)
    {
        if(await ForBank(bank) is not {} current)
        {
            if(ids!=null)throw new NotSupportedException("Scene Names required.");
            return;
        }
        ids??=new byte[8];
        if(current.Ids.SequenceEqual(ids))return;
        if(verifyOnly)throw new IOException("Stored Scene names differ. Check the destination and backup.");
        await current.Set(ids);
    }
}
