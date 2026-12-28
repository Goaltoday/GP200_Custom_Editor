using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Gp200.Replica;

public enum EditorProfile { Stock, MX42 }
public sealed record EffectIdentity(int PhysicalSlot,int EffectiveFamily,int Ordinal,uint WireCode,bool IsNone,bool Known);

public sealed partial class Catalog
{
    public EditorProfile Profile {get;private set;}=EditorProfile.Stock;
    public bool IsMx42=>Profile==EditorProfile.MX42;
    readonly Dictionary<(int family,int ordinal),AlgorithmInfo> mxAlgorithms=[];
    int[] mxCounts=[];
    readonly Dictionary<uint,AlgorithmInfo> mxCabTemplates=[];
    uint[] mxCabBaseline=[];
    readonly Dictionary<uint,uint> mxObservedCabSceneKeys=[];
    internal bool HasMx42DeviceCabMap {get;private set;}
    public string[] Mx42NamLabels {get;private set;}=Enumerable.Range(1,32).Select(i=>$"NAM {i:00} Â· installed name unknown").ToArray();
    const string MxCatalogHash="E4469E6DBDBE16393A0E619229DD910ED32EA2C548E231BB2C720A87B0F40904";
    static JsonDocument ReadCatalogFile(string name,string expected)
    {
        var text=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Data",name)).Replace("\r\n","\n");
        var data=System.Text.Encoding.UTF8.GetBytes(text);
        if(Convert.ToHexString(SHA256.HashData(data))!=expected)
            throw new InvalidDataException($"Unexpected editor catalog. Restore {name} from the matching release.");
        return JsonDocument.Parse(data);
    }
    public static readonly string[] FamilyNames=[..PresetDocument.Modules,"NAM"];
    internal void ApplyMx42()
    {
        using var doc=ReadCatalogFile("mx42-catalog.json",MxCatalogHash);
        var root=doc.RootElement;
        if(root.GetProperty("schema").GetString()!="gp200-mx42-catalog/v1")throw new InvalidDataException("Unsupported editor catalog.");
        mxCounts=root.GetProperty("counts").EnumerateArray().Select(x=>x.GetInt32()).ToArray();
        if(mxCounts.Length!=12||mxCounts.Any(c=>c<1||c>256)||mxCounts[11]!=32)throw new InvalidDataException("Invalid universal catalog counts.");
        foreach(var a in root.GetProperty("algorithms").EnumerateArray())
        {
            int f=a.GetProperty("family").GetInt32(),i=a.GetProperty("ordinal").GetInt32();
            if(f is <0 or >11||i<0||i>=mxCounts[f])throw new InvalidDataException("Invalid universal algorithm identity.");
            var parameters=a.GetProperty("parameters").EnumerateArray().Select(p=>new ParameterInfo(p.GetProperty("index").GetInt32(),p.GetProperty("name").GetString()!,p.GetProperty("kind").GetString()!,p.GetProperty("unit").GetString()!,p.GetProperty("min").ToString()+" â€¦ "+p.GetProperty("max"),p.GetProperty("default").GetSingle().ToString("R",CultureInfo.InvariantCulture)){
                Attributes=p.GetProperty("attributes").EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value.GetString()!),
                Menus=p.GetProperty("menus").EnumerateArray().Select(m=>new ParameterMenu(m.GetProperty("Name").GetString()!,m.GetProperty("Value").GetSingle())).ToArray()
            }).ToArray();
            if(parameters.Any(p=>p.Slot is <0 or >12)||parameters.Select(p=>p.Slot).Distinct().Count()!=parameters.Length)throw new InvalidDataException("MX42 DSP/control word ownership collision.");
            mxAlgorithms.Add((f,i),new(FamilyNames[f],a.GetProperty("nativeCode").GetUInt32(),a.GetProperty("name").GetString()!,parameters,null){ResourceName=a.GetProperty("resourceName").GetString()!});
        }
        if(mxAlgorithms.Count!=mxCounts.Sum())throw new InvalidDataException("Incomplete universal catalog.");
        mxCabBaseline=Enumerable.Range(0,mxCounts[5]).Select(i=>mxAlgorithms[(5,i)].Code).ToArray();
        foreach(uint id in mxCabBaseline)mxCabTemplates.Add(id,mxAlgorithms[(5,Array.IndexOf(mxCabBaseline,id))]);
        Profile=EditorProfile.MX42;
        FirmwareHash="MX42-catalog-"+MxCatalogHash;
        ProfileStatus="MX42 Â· selected locally, not discovered by USB Â· native live editing Â· protocol limits apply Â· NAM installed names unknown";
    }
    internal bool HasDrop=>IsMx42&&mxCounts[0]==32;
    internal void SetDrop(bool enabled)
    {
        if(!IsMx42||enabled==HasDrop)return;
        mxCounts[0]=enabled?32:31;
        if(!enabled){mxAlgorithms.Remove((0,31));return;}
        ParameterInfo Knob(int i,string name,int max,string initial)=>new(i,name,"Knob","","0 … "+max,initial){
            Attributes=new Dictionary<string,string>{{"Dmin","0"},{"Dmax",max.ToString(CultureInfo.InvariantCulture)},{"Step","1"}}};
        mxAlgorithms[(0,31)]=new(FamilyNames[0],0x0400f084u,"Drop Tune",
            [Knob(0,"Drop",12,"2"),Knob(1,"Tracking",100,"75"),Knob(2,"Tone",100,"100"),Knob(3,"Mix",100,"100")],null){ResourceName="Drop Tune"};
    }
    internal static bool IsDrop(uint code)=>code is 0x0400f084 or 0xe9000020;
    public EffectIdentity Identity(int slot,uint code)
    {
        if(slot is <0 or >10)throw new ArgumentOutOfRangeException(nameof(slot));
        if(!IsMx42)return new(slot,slot,-1,code,false,Find(slot,code)!=null);
        int prefix=(int)(code>>24);
        if(prefix==0xeb)
        {
            var installed=Fx.ByCode(code);
            return installed==null?new(slot,-1,-1,code,false,false):new(slot,installed.FamilyId,installed.Ordinal,code,false,true);
        }
        if(prefix==0xea){int i=(int)(code&65535);bool ok=(code&0xffff0000)==0xea0b0000&&i<=32;return new(slot,11,i,code,ok&&i==32,ok);}
        if(prefix is >=0xe5 and <=0xe9)
        {
            int f=(int)((code>>16)&15),i=(int)(code&65535);bool ok=(code&0x00f00000)==0&&f<12&&i<=mxCounts[f];
            if(f==0&&i==31)i=mxCounts[0];
            else if(f==0&&i==32&&HasDrop)i=31;
            else i=EqOrdinal(f,i);
            return new(slot,f,i,code,ok&&i==mxCounts[f],ok&&!Fx.Overrides(f,i));
        }
        foreach(var pair in mxAlgorithms.Where(x=>x.Key.family==slot))if(pair.Value.Code==code)return new(slot,slot,pair.Key.ordinal,code,false,!Fx.Overrides(slot,pair.Key.ordinal));
        return new(slot,-1,-1,code,false,false);
    }
    // USB capability flags alone do not distinguish these firmware generations.
    // Key by family and ordinal, independently of owner and native/universal ID.
    internal const uint StereoStamp=0x41435334;
    readonly record struct InputLayout(int Slot,uint Stamp)
    {
        internal bool Delay=>Stamp!=StereoStamp;
        internal bool Tagged(Effect effect)=>BitConverter.SingleToUInt32Bits(effect.Parameters[Slot+1])==Stamp;
        internal void Validate(Effect effect)
        {
            if(!Tagged(effect)||effect.Parameters[Slot] is not (0 or 1))
                throw new InvalidDataException($"Invalid Input selector or marker in block {effect.Module+1}.");
        }
    }
    static InputLayout? Layout(EffectIdentity id)
    {
        if(!id.Known||id.IsNone||id.WireCode>>24==0xeb)return null;
        return (id.EffectiveFamily,id.Ordinal) switch
        {
            (7,0 or 1 or 3)=>new(4,StereoStamp),
            (7,2)=>new(1,StereoStamp),
            (7,4)=>new(7,StereoStamp),
            (8,8 or 13 or 14 or 15)=>new(id.Ordinal==13?7:5,0x444c5900u|(uint)id.Ordinal),
            _=>null
        };
    }
    Dictionary<(int,int),bool> inputs=[];
    bool? namEq;
    internal void ResetParameterLayouts(){if(IsMx42){SetEq(0);SetDrop(false);}namEq=null;inputs.Clear();Fx=FxInventory.Empty;}
    static readonly ParameterInfo stereoSwitch=new(4,"Stereo In","Switch","","0 … 1","0")
    {
        Attributes=new Dictionary<string,string>{{"Min","0"},{"Max","1"},{"step","1"}},
        Menus=[new("OFF",0),new("ON",1)]
    };
    static readonly ParameterInfo delayInput=stereoSwitch with
    {
        Name="Input",Kind="Combox",Menus=[new("L",0),new("L+R",1)]
    };
    internal bool NeedsInputDiscovery(int slot,uint code)
    {
        var id=Identity(slot,code);
        return Layout(id)!=null&&!inputs.ContainsKey((id.EffectiveFamily,id.Ordinal));
    }
    // A standalone PRST has no ownership masks. Do not let a connected device
    // turn legacy padding into an editable parameter, or learn from a file.
    internal static Catalog? LocalInputCatalog(PresetDocument preset)
    {
        var current=CatalogRuntime.Current;
        if(!current.IsMx42)return null;
        Catalog? local=null;
        bool nativeDrop=Enumerable.Range(0,11).Any(i=>IsDrop(preset.GetEffect(i).Code));
        for(int slot=0;slot<11;slot++)
        {
            var effect=preset.GetEffect(slot);
            var id=current.Identity(slot,effect.Code);
            var candidate=Layout(id);
            if(candidate==null&&!nativeDrop)continue;
            if(local==null)
            {
                local=Configured(AppPreferences.Load());
                local.UseFx(current);
                local.SetEq(current.EqModels);local.SetDrop(current.HasDrop||nativeDrop);
                local.namEq=current.namEq;
                if(current.HasMx42DeviceCabMap)local.ApplyMx42CabMap(Enumerable.Range(0,current.mxCounts[5]).Select(i=>current.mxAlgorithms[(5,i)].Code).ToArray());
            }
            if(candidate is not {} layout)continue;
            bool tagged=layout.Tagged(effect);
            if(tagged)layout.Validate(effect);
            var key=(id.EffectiveFamily,id.Ordinal);
            if(!local.inputs.TryAdd(key,tagged)&&local.inputs[key]!=tagged)
                throw new InvalidDataException("Mixed input layouts for one model in the same preset.");
        }
        return local;
    }
    // The marker is part of the stored PRST, never a TLV 5 parameter.
    internal void PrepareDelayInputs(PresetDocument copy)
    {
        for(int m=0;m<11;m++)
        {
            var effect=copy.GetEffect(m);
            var id=Identity(m,effect.Code);
            if(Layout(id) is not {Delay:true} layout)continue;
            bool extended=inputs.GetValueOrDefault((8,id.Ordinal));
            if(layout.Tagged(effect))
            {
                layout.Validate(effect);
                if(!extended)throw new InvalidDataException($"Read {Find(m,effect.Code)?.Name} on a compatible GP-200 before importing this Input selection.");
            }
            else if(extended)copy.SetParameter(m,layout.Slot,0,this);
        }
    }
    internal async Task DiscoverParameterLayouts(PresetDocument active)
    {
        if(!IsMx42||!Mx42Integration.Supports(Mx42Capability.SceneSnapshot))return;
        for(int slot=0;slot<11;slot++)
        {
            uint code=active.GetEffect(slot).Code;
            if((EqModels==0&&UniversalEq(code,6))||(EqModels!=7&&IsPeqCode(code))){
                if(await Mx42SceneUsb.ReadAvailable() is {} available)ObserveLayouts(active,available);
                return;
            }
            var id=Identity(slot,code);
            if(!id.Known||id.IsNone)continue;
            bool unknownNam=id.EffectiveFamily==11&&!namEq.HasValue;
            if(unknownNam||NeedsInputDiscovery(slot,code))
            {
                if(await Mx42SceneUsb.ReadAvailable() is {} available)ObserveLayouts(active,available);
                return;
            }
        }
    }
    void ObserveLayouts(PresetDocument active,Mx42SceneSnapshot snapshot,bool file=false)
    {
        if(snapshot.Slot!=active.Index)throw new IOException("Active preset changed during effect discovery.");
        int models=DetectEq(active,snapshot,file);
        var layouts=new Dictionary<(int,int),bool>(inputs);
        var eq=namEq;
        for(int slot=0;slot<11;slot++)
        {
            var effect=active.GetEffect(slot);
            var id=Identity(slot,effect.Code);
            if(!id.Known||id.IsNone)continue;
            bool nam=id.EffectiveFamily==11;
            var input=Layout(id);
            if(!nam&&input==null)continue;
            if(snapshot.Key(slot)!=((uint)id.EffectiveFamily<<24|(uint)id.Ordinal)||snapshot.Ordinal(slot)!=id.Ordinal)
                throw new IOException("Scene identity changed during effect discovery. Read the GP-200 again.");
            int count=input?.Slot??2;
            int chain=slot==10?SceneLayout.ChainMask:0;
            int mask=snapshot.Mask(slot);
            bool extended=mask==(chain|((1<<(nam?5:count+1))-1));
            bool conflict=nam ? eq.HasValue&&eq!=extended :
                !layouts.TryAdd((id.EffectiveFamily,id.Ordinal),extended)&&layouts[(id.EffectiveFamily,id.Ordinal)]!=extended;
            if((!extended&&mask!=(chain|((1<<count)-1)))||
               (nam&&extended&&BitConverter.SingleToUInt32Bits(effect.Parameters[5])!=0x45514e31u)||conflict)
                throw new InvalidDataException($"Unsupported Scene mask 0x{mask:X4} in slot {slot+1}.");
            if(input is {Delay:true} layout)
            {
                if(extended)layout.Validate(effect);
                else if(layout.Tagged(effect))throw new InvalidDataException("Delay marker conflicts with Scene ownership.");
            }
            if(nam)eq=extended;
        }
        SetEq(models);namEq=eq;inputs=layouts;
    }

    // Offline Scene files use CAB ordinals. Keep the native IDs in the matching catalog order.
    internal void ConfigureSceneFile(PresetDocument live,Mx42SceneSnapshot snapshot)
    {
        if(!IsMx42)throw new NotSupportedException("Open Scene files using the Custom profile.");
        SetDrop(snapshot.Wide||Enumerable.Range(0,11).Any(i=>IsDrop(live.GetEffect(i).Code)||snapshot.Key(i)==32));
        int[] cabOrder=[0,1,2,20,11,3,4,18,27,22,30,17,14,19,31,32,33,34,48,43,
            8,15,5,6,7,16,10,13,36,9,25,12,21,23,24,26,28,29,35,37,38,39,40,41,
            42,44,45,46,47,49,50,55,51,57,53,54,52,56,59,58];
        uint cab=live.GetEffect(5).Code;
        // Preserve the template order for legacy files that explicitly identify it.
        int legacy=Array.IndexOf(mxCabBaseline,cab);
        if(legacy<0||legacy>=cabOrder.Length||cabOrder[legacy]==legacy||snapshot.Key(5)!=(0x05000000u|(uint)legacy))
            ApplyMx42CabMap(cabOrder.Select(i=>mxCabBaseline[i]).Concat(mxCabBaseline.Skip(cabOrder.Length)).ToArray());
        ObserveLayouts(live,snapshot,true);
    }
    internal int SceneMask(int slot,uint code)
    {
        var algorithm=Find(slot,code)??throw new InvalidDataException("Unknown Scene algorithm.");
        int mask=slot==10?SceneLayout.ChainMask:0;
        foreach(var p in algorithm.Parameters)mask|=1<<p.Slot;
        return mask;
    }
    internal AlgorithmInfo? MxFind(int slot,uint code)
    {
        var id=Identity(slot,code);if(!id.Known)return null;
        if(Fx.ByCode(code) is {} installed)
            return installed with{PhysicalSlot=slot,Parameters=slot==10&&installed.Parameters.Count>13?
                installed.Parameters.Take(13).ToArray():installed.Parameters};
        var algorithm=id.IsNone?new AlgorithmInfo(FamilyNames[id.EffectiveFamily],code,"NONE",[],null){ResourceName="NONE"}:mxAlgorithms[(id.EffectiveFamily,id.Ordinal)];
        if(id is {EffectiveFamily:6,Ordinal:6,IsNone:false}&&slot==10)algorithm=peqVol;
        if(id.EffectiveFamily==11&&!id.IsNone)
        {
            algorithm=algorithm with{Name=Mx42NamLabels[id.Ordinal]};
            if(namEq==true)
            {
                var input=algorithm.Parameters[0];
                algorithm=algorithm with{Parameters=[input,input with{Slot=2,Name="Bass"},input with{Slot=3,Name="Middle"},input with{Slot=4,Name="Treble"},algorithm.Parameters[1]]};
            }
        }
        if(Layout(id) is {} layout&&inputs.GetValueOrDefault((id.EffectiveFamily,id.Ordinal)))
        {
            var control=layout.Delay?delayInput:stereoSwitch;
            algorithm=algorithm with{Parameters=[..algorithm.Parameters,control with{Slot=layout.Slot}],StereoSlot=layout.Slot,SelectorStamp=layout.Stamp};
        }
        return algorithm with{Code=code,PhysicalSlot=slot,FamilyId=id.EffectiveFamily,Ordinal=id.Ordinal,IsNone=id.IsNone};
    }
    public AlgorithmInfo[] ForFamily(int slot,int family)
    {
        if(!IsMx42)return ForModule(slot);
        if(slot is <0 or >10||family is <0 or >11)throw new ArgumentOutOfRangeException();
        return Enumerable.Range(0,mxCounts[family]+1).Select(i=>MxFind(slot,WireCode(slot,family,i))).OfType<AlgorithmInfo>().ToArray();
    }
    public uint WireCode(int slot,int family,int ordinal)
    {
        if(!IsMx42||slot is <0 or >10||family is <0 or >11||ordinal<0||ordinal>mxCounts[family])throw new ArgumentOutOfRangeException();
        if(family==11)return 0xea0b0000u|(uint)ordinal;
        if(Fx.Code(family,ordinal) is uint installed)return installed;
        if(family==0&&HasDrop&&ordinal>=31)return ordinal==32?0xe900001fu:slot==0?0x0400f084u:0xe9000020u;
        return family==slot&&ordinal<mxCounts[family]?mxAlgorithms[(family,ordinal)].Code:0xe9000000u|((uint)family<<16)|(uint)EqOrdinal(family,ordinal);
    }
    public AlgorithmInfo[] ForEffect(int slot,uint code)=>IsMx42&&Identity(slot,code) is {Known:true} id?ForFamily(slot,id.EffectiveFamily):ForModule(slot);
    public string FamilyLabel(int slot,uint code)=>IsMx42?(Identity(slot,code) is {Known:true} id?FamilyNames[id.EffectiveFamily]:"UNKNOWN"):PresetDocument.Modules[slot];
    public static bool ControlWord(Catalog catalog,int module,int slot)=>catalog.IsMx42&&module==10&&(catalog.IsMx42?slot is 13 or 14:slot is >=12 and <=14);
    internal void InvalidateMx42DeviceNames()
    {
        if(!IsMx42)return;
        Mx42NamLabels=Enumerable.Range(1,32).Select(i=>$"NAM {i:00} Â· installed name unknown").ToArray();
    }
    internal void AcceptMx42DeviceNames(string[] labels)
    {
        if(!IsMx42||labels.Length!=32)throw new InvalidDataException("Invalid NAM device labels");
        Mx42NamLabels=labels;
    }
    internal void UpdateMxName(int family,uint nativeCode,string name)
    {
        foreach(var key in mxAlgorithms.Where(p=>p.Key.family==family&&p.Value.Code==nativeCode).Select(p=>p.Key).ToArray())mxAlgorithms[key]=mxAlgorithms[key] with{Name=name};
        if(family==5&&mxCabTemplates.TryGetValue(nativeCode,out var template))mxCabTemplates[nativeCode]=template with{Name=name};
    }
    // CAB code low bits are stable native IDs, not ordinals. Only a complete
    // device table can reorder templates and the universal CAB/NONE namespace.
    internal void ApplyMx42CabMap(IReadOnlyList<uint> ids)
    {
        if(!IsMx42||ids.Count is <1 or >256||ids.Distinct().Count()!=ids.Count||ids.Any(id=>!mxCabTemplates.ContainsKey(id)))throw new InvalidDataException("Invalid or unsupported complete MX42 CAB identity map.");
        var rows=ids.Select(id=>mxCabTemplates[id]).ToArray();
        foreach(var key in mxAlgorithms.Keys.Where(k=>k.family==5).ToArray())mxAlgorithms.Remove(key);
        for(int i=0;i<rows.Length;i++)mxAlgorithms.Add((5,i),rows[i]);
        mxCounts[5]=rows.Length;mxObservedCabSceneKeys.Clear();HasMx42DeviceCabMap=true;
    }
    internal void ClearDeviceCabMap()
    {
        if(!IsMx42)return;
        foreach(var key in mxAlgorithms.Keys.Where(k=>k.family==5).ToArray())mxAlgorithms.Remove(key);
        for(int i=0;i<mxCabBaseline.Length;i++)mxAlgorithms.Add((5,i),mxCabTemplates[mxCabBaseline[i]]);
        mxCounts[5]=mxCabBaseline.Length;mxObservedCabSceneKeys.Clear();HasMx42DeviceCabMap=false;
    }
    internal uint SceneKeyForIdentity(int slot,uint code)
    {
        var id=Identity(slot,code);if(!id.Known)throw new InvalidDataException("Unknown MX42 identity in Scene context.");
        if(EqModels==0&&UniversalEq(code,6))throw new InvalidDataException("EQ catalog not identified. Read an EQ NONE preset on the pedal before restoring Scenes.");
        if(!HasMx42DeviceCabMap&&slot==5&&id.EffectiveFamily==5&&!id.IsNone&&(code>>24)==0x0a)
        {
            if(mxObservedCabSceneKeys.TryGetValue(code,out uint observed))return observed;
            if(Mx42Integration.Supports(Mx42Capability.SceneSnapshot))throw new NotSupportedException("This firmware does not publish the complete CAB map. Read a stable live Scene context to verify this CAB identity before exporting or copying; no write was sent.");
        }
        return (uint)id.EffectiveFamily<<24|(uint)id.Ordinal;
    }
    // Called only by the stable USB capture path, never by bundle/file import.
    // One observed legacy native CAB pair does not reorder the catalog or grant
    // any unobserved code an ordinal. New connections discard all such pairs.
    internal void ObserveCabSceneKeys(PresetDocument before,Mx42SceneSnapshot snapshot,PresetDocument after)
    {
        if(!IsMx42||HasMx42DeviceCabMap)return;
        var data=snapshot.ToBytes();
        if(before.Index!=snapshot.Slot||before.Index!=after.Index||!PresetComparison.EquivalentFunctional(before,after,this)||!Mx42PresetBundle.SameWords(before,after)||!before.Chain.SequenceEqual(data.AsSpan(77,11).ToArray())||data[88]!=before.RoutingRaw[0]||data[89]!=before.RoutingRaw[1]||data[92]!=before.FxLoopMode||!Mx42PresetBundle.SameWords(before,snapshot.ApplySceneWords(before,snapshot.LiveWords)))throw new InvalidDataException("CAB identity observation requires an unchanged live preset and Scene context.");
        var candidate=new Dictionary<uint,uint>(mxObservedCabSceneKeys);
        for(int slot=0;slot<11;slot++)
        {
            uint code=before.GetEffect(slot).Code;if(after.GetEffect(slot).Code!=code)throw new InvalidDataException("CAB observation changed algorithm identity.");
            var id=Identity(slot,code);uint key=BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(94+4*slot));
            if(!id.Known||data[66+slot]!=(key&65535))throw new InvalidDataException("Invalid Scene selection identity for CAB observation.");
            int expectedMask=SceneMask(slot,code);
            if(BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(138+2*slot))!=expectedMask)throw new InvalidDataException("CAB observation ownership mask differs.");
            if(slot==5&&id.EffectiveFamily==5&&!id.IsNone&&(code>>24)==0x0a)
            {
                if((key>>24)!=5||(key&0x00ffffff)>=mxCounts[5]||candidate.TryGetValue(code,out uint old)&&old!=key||candidate.Any(pair=>pair.Key!=code&&pair.Value==key))throw new InvalidDataException("Conflicting or invalid native CAB Scene identity.");
                candidate[code]=key;
            }
            else if(key!=((uint)id.EffectiveFamily<<24|(uint)id.Ordinal))throw new InvalidDataException("Non-CAB Scene identity differs during CAB observation.");
        }
        mxObservedCabSceneKeys.Clear();foreach(var pair in candidate)mxObservedCabSceneKeys.Add(pair.Key,pair.Value);
    }
}

public sealed record Mx42ChainConfig(int Start,int Split,int End,int Align,bool Inverted,float Blend)
{
    public static Mx42ChainConfig Decode(uint word,float blend)
    {
        var c=new Mx42ChainConfig((int)(word>>8)&15,(int)(word>>12)&15,(int)(word>>16)&15,(int)(word&127)-32,(word&128)!=0,blend);
        if((word&0xfff00000)!=0x43400000||!c.Valid)throw new InvalidDataException("Invalid MX42 CHAIN packed word/BLEND.");return c;
    }
    public bool Valid=>Start>=0&&Start<=Split&&Split<=End&&End<=11&&Align is >=-32 and <=32&&float.IsFinite(Blend)&&Blend is >=0 and <=100;
    public uint Pack()=>Valid?0x43400000u|((uint)End<<16)|((uint)Split<<12)|((uint)Start<<8)|(Inverted?128u:0)|(uint)(Align+32):throw new InvalidDataException("Invalid MX42 CHAIN config.");
    public static Mx42ChainConfig Read(PresetDocument p)
    {var e=p.GetEffect(10);return Decode(BitConverter.SingleToUInt32Bits(e.Parameters[13]),e.Parameters[14]);}
    public void Write(PresetDocument p)
    {
        var e=p.GetEffect(10);var v=e.Parameters.ToArray();v[13]=BitConverter.UInt32BitsToSingle(Pack());v[14]=Blend;p.SetEffect(10,e.Enabled,v);
    }
    public static Mx42ChainConfig GetOrDefault(PresetDocument p)
    {try{return Read(p);}catch(InvalidDataException){int s=p.RoutingRaw[0],r=p.RoutingRaw[1],split=ChainRouting.Extended(p.FxLoopMode)?p.FxLoopMode&15:s;return new(s,split,r,0,false,50);}}
}



