using System.Buffers.Binary;
using System.Text;

namespace Gp200.Replica;

// Read only the envelope needed for a preview and the destination fit check.
// The device validates the opaque package before any persistent request.
internal sealed class FxPackage
{
    internal const int Limit=57344;
    internal readonly string Name;
    internal readonly int Stored;
    internal readonly uint Revision;
    readonly byte[] data;
    internal int Length=>data.Length;
    internal byte[] Chunk(int offset,int max)=>data.AsSpan(offset,Math.Min(max,Length-offset)).ToArray();
    internal static FxPackage Open(string path)
    {
        if(!string.Equals(Path.GetExtension(path),".fxlab",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .fxlab package.");
        using var file=File.OpenRead(path);
        if(file.Length is <1080 or >Limit)throw new InvalidDataException("Unsupported FX Lab file size.");
        var bytes=new byte[file.Length];
        file.ReadExactly(bytes);
        return new FxPackage(bytes);
    }
    FxPackage(byte[] bytes)
    {
        uint Word(int at)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
        int size=bytes.Length;
        uint format=Word(12),body=Word(28);
        if(Word(0)!=0x314c5846||Word(4)!=size||format is not (36 or 0x10024)||
           Word(20)!=size-16||Word(24)!=1024||body!=size-1040||body>53248||body%4!=0||
           (format==0x10024&&body<44))
            throw new InvalidDataException("Invalid FXL1 envelope.");
        int end=format==0x10024?1020:1024;
        uint label=Word(72);
        if(label<76||label>=end)throw new InvalidDataException("Invalid FX Lab name.");
        Name=ReadName(bytes.AsSpan(16+(int)label,Math.Min(32,end-(int)label)));
        int n=end;
        while(n>0&&bytes[16+n-1]==0)n--;
        Stored=Math.Min(size,24+Math.Min(end,(n+4)&~3)+(int)body);
        data=bytes;
        Revision=Crc32.Compute(data);
    }
    internal static string ReadName(ReadOnlySpan<byte> bytes)
    {
        int n=bytes.IndexOf((byte)0);
        if(n<1||bytes[..n].ContainsAnyExceptInRange((byte)32,(byte)126))
            throw new InvalidDataException("Invalid FX Lab name.");
        return Encoding.ASCII.GetString(bytes[..n]);
    }
}

internal sealed record FxDestination(uint Key,int Family,int Ordinal,int Capacity,string NativeName,
    uint? CurrentId,string? CurrentName,bool InUse,bool Disabled,uint Generation)
{
    internal string Label=>$"{Key:000}   {Catalog.FamilyNames[Family]}  ·  {NativeName}";
    internal bool Fits(FxPackage package)=>package.Stored<=Capacity;
}

public sealed partial class Catalog
{
    // Only the logical key, catalog coordinates and usable capacity are needed.
    internal IReadOnlyList<FxDestination> FxDestinations(PresetDocument preset)
    {
        if(!IsMx42||!Fx.SupportsLoad)throw new NotSupportedException("FX Lab loading requires the current Custom profile.");
        var active=Enumerable.Range(0,11).Select(i=>Identity(i,preset.GetEffect(i).Code)).ToList();
        if(active.Any(x=>x.EffectiveFamily<0))
            throw new InvalidDataException("Unidentified active effect. Select a known preset and refresh FX Lab.");
        using var file=ReadCatalogFile("fxlab-targets.json","77BC0DF519D33DFCAED873E2F7D909979D55D7EB04B9B82A32FCD01F7FC8274B");
        var targets=new List<FxDestination>();
        var seen=new HashSet<(int,int)>();
        foreach(var t in file.RootElement.EnumerateArray())
        {
            uint key=t.GetProperty("key").GetUInt32();
            int family=t.GetProperty("family").GetInt32(),index=t.GetProperty("ordinal").GetInt32();
            int capacity=t.GetProperty("capacity").GetInt32();
            if(key!=targets.Count+1||!seen.Add((family,index))||capacity is <1 or >FxPackage.Limit||
               !mxAlgorithms.TryGetValue((family,index),out var native))
                throw new InvalidDataException("Invalid FX Lab destination catalog.");
            uint? code=Fx.Code(family,index);
            bool used=active.Any(x=>!x.IsNone&&x.EffectiveFamily==family&&x.Ordinal==index);
            targets.Add(new(key,family,index,capacity,native.Name,code,code is uint id?Fx.ByCode(id)?.Name:null,
                used,!code.HasValue&&Fx.Overrides(family,index),Fx.Generation));
        }
        if(targets.Count!=124)throw new InvalidDataException("Incomplete FX Lab destination catalog.");
        return targets;
    }
}
