using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Gp200.Replica;

// Descriptor discovery is read-only. Installation uses the separate FX Lab dialog.
// A model revision identifies a wire ID. The catalog generation identifies a scan.
internal sealed class FxInventory
{
    internal delegate Task<Mx42Reply> Query(byte op,uint revision,uint key,uint page);
    const uint Count=124;
    readonly Dictionary<(int,int),AlgorithmInfo?> replacements=[];
    readonly Dictionary<uint,AlgorithmInfo> installed=[];
    readonly byte[] summary;
    FxInventory(byte[] data)=>summary=data;
    internal static readonly FxInventory Empty=new([]);
    internal bool SupportsLoad=>summary.Length==96&&(U(summary,20)&0x1f)==0x1f;
    internal uint Generation=>summary.Length==96?U(summary,36):0;
    internal static uint DirectId(uint key,uint revision)=>
        0xeb000000u|((revision^(revision>>24)^unchecked(key*0x9e3779b9u))&0xffffff);
    internal int InstalledCount=>installed.Count;
    internal bool Overrides(int family,int index)=>replacements.ContainsKey((family,index));
    internal AlgorithmInfo? ByCode(uint code)=>installed.GetValueOrDefault(code);
    internal uint? Code(int family,int index)=>replacements.GetValueOrDefault((family,index))?.Code;
    static uint U(byte[] data,int at)=>BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
    static string Label(byte[] data,int length)
    {
        int n=Array.IndexOf(data,(byte)0,64,length)-64;
        if(n<1||data.AsSpan(64,n).ContainsAnyExceptInRange((byte)32,(byte)126))
            throw new InvalidDataException("Invalid FX Lab label.");
        return Encoding.ASCII.GetString(data,64,n);
    }
    static ParameterInfo Parameter(byte[] page,int index)
    {
        float Read(int i)=>BinaryPrimitives.ReadSingleLittleEndian(page.AsSpan(44+i*4));
        static string Num(float f)=>f.ToString("R",CultureInfo.InvariantCulture);
        float lo=Read(0),hi=Read(1),step=Read(2),def=Read(3);
        if(!float.IsFinite(lo)||!float.IsFinite(hi)||!float.IsFinite(step)||!float.IsFinite(def)||
            !float.IsFinite(hi-lo)||lo>hi||step<=0||def<lo||def>hi)
            throw new InvalidDataException("Invalid FX Lab parameter range.");
        return new(index,Label(page,24),"Knob","",Num(lo)+" … "+Num(hi),Num(def))
        {Attributes=new Dictionary<string,string>{{"Min",Num(lo)},{"Max",Num(hi)},{"step",Num(step)}}};
    }
    static async Task<byte[]> Page(Query query,uint key=0,uint revision=0,uint page=0)
    {
        var reply=await query(8,revision,key,page);
        var b=reply.Payload;
        if(reply.Status!=0||reply.Arg0!=key||reply.Arg1!=page||b.Length!=96||
            U(b,0)!=0x31435846||U(b,4)!=1||U(b,12)!=key||
            (key==0?(U(b,8)!=4||U(b,16)!=Count||U(b,24)!=15||U(b,28)!=96):
                (U(b,36)!=page||U(b,40)!=unchecked(page-1)||reply.Revision!=U(b,24))))
            throw new InvalidDataException("Unexpected FX Lab page. Reconnect to refresh the catalog.");
        return b;
    }
    static async Task<byte[]> Summary(Query query)
    {
        for(int i=0;i<4;i++)
        {
            var b=await Page(query);
            if(U(b,32)==1)return b;
            if(U(b,32)!=2)break;
            if(i<3)await Task.Delay(60);
        }
        throw new IOException("FX Lab catalog unavailable. Finish loading the effects and reconnect.");
    }
    internal static async Task<FxInventory> Read(Query query,int[] counts)
    {
        Mx42Reply profile;
        try{profile=await query(9,0,0,0);}
        catch(Exception e) when(e is IOException or TimeoutException){return Empty;}
        if(profile is not {Status:0,Arg0:0x52333238,Arg1:Count,Payload.Length:0})return Empty;
        var start=await Summary(query);
        var result=new FxInventory(start);
        bool direct=result.SupportsLoad;
        for(int i=0;i<Count;i++)
        {
            bool Bit(int offset)=>(start[offset+i/8]&(1<<(i%8)))!=0;
            bool present=Bit(40),disabled=Bit(56);
            if(!present&&!disabled)continue;
            uint key=(uint)i+1;
            var h=await Page(query,key);
            int family=(int)U(h,16),index=(int)U(h,20);
            if(present==disabled||U(h,8)!=(present?1u:2u)||family is <0 or >10||index<0||index>=counts[family]||
                !result.replacements.TryAdd((family,index),null))
                throw new InvalidDataException("Inconsistent FX Lab target.");
            // A disabled or unsupported replacement must never inherit the native controls.
            if(!direct||disabled)continue;
            uint revision=U(h,24),n=U(h,32);
            if(n>15||U(h,28)==0)throw new InvalidDataException("Invalid FX Lab descriptor.");
            var parameters=new ParameterInfo[n];
            for(uint j=1;j<=n;j++)
            {
                var b=await Page(query,key,revision,j);
                if(!b.AsSpan(8,28).SequenceEqual(h.AsSpan(8,28)))
                    throw new InvalidDataException("FX Lab descriptor changed during discovery.");
                parameters[j-1]=Parameter(b,(int)j-1);
            }
            uint code=DirectId(key,revision);
            var algorithm=new AlgorithmInfo(Catalog.FamilyNames[family],code,Label(h,32),parameters,null)
                {FamilyId=family,Ordinal=index,ResourceName="FX Lab"};
            if(!result.installed.TryAdd(code,algorithm))throw new InvalidDataException("Ambiguous FX Lab identity.");
            result.replacements[(family,index)]=algorithm;
        }
        await result.Check(query);
        return result;
    }
    internal static async Task VerifyTarget(Query query,FxDestination target,uint? revision=null,uint? generation=null,string? name=null)
    {
        var h=await Page(query,target.Key,revision??0);
        bool installed=revision.HasValue||target.CurrentId.HasValue;
        if(U(h,16)!=target.Family||U(h,20)!=target.Ordinal||U(h,8)!=(installed?1u:0u)||
            (installed&&(U(h,28)==0||U(h,32)>15||Label(h,32)!=(name??target.CurrentName)))||
            (revision.HasValue?(U(h,24)!=revision||U(h,28)!=generation):
                installed&&DirectId(target.Key,U(h,24))!=target.CurrentId))
            throw new InvalidDataException("FX Lab destination changed or could not be verified. Refresh the list.");
    }
    internal async Task Check(Query query)
    {
        if(summary.Length==0)return;
        var current=await Summary(query);
        if(!current.SequenceEqual(summary))throw new IOException("FX Lab changed. Reconnect before editing.");
    }
}

public sealed partial class Catalog
{
    internal FxInventory Fx {get;private set;}=FxInventory.Empty;
    static Task<Mx42Reply> ReadFx(byte op,uint revision,uint key,uint page)=>Mx42Integration.Request(6,op,revision,key,page);
    internal async Task DiscoverFx(FxInventory.Query? reader=null)
    {
        if(!IsMx42||!Mx42Integration.Supports(Mx42Capability.PresetAdmission))return;
        Fx=await FxInventory.Read(reader??ReadFx,mxCounts);
    }
    internal void UseFx(Catalog source)
    {
        if(IsMx42)Fx=source.Fx;
    }
    internal async Task CheckFx(PresetDocument preset,PresetDocument? before=null)
    {
        if(Fx==FxInventory.Empty)return;
        for(int i=0;i<11;i++)
        {
            uint code=preset.GetEffect(i).Code;
            if(before==null||before.GetEffect(i).Code!=code||
                code>>24==0xeb&&!before.GetEffect(i).Parameters.AsSpan().SequenceEqual(preset.GetEffect(i).Parameters))
            {
                await Fx.Check(ReadFx);
                return;
            }
        }
    }
}
