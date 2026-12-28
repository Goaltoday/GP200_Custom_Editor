using System.Buffers.Binary;
using System.Text.Json;

namespace Gp200.Replica;

internal sealed record FootswitchColors(byte[] Pairs,uint Revision,byte Status)
{
    internal const int Count=8;
    const byte Get=2,Set=3;
    static string Text(string en,string es)=>UiText.Language=="es"?es:en;
    static bool Valid(byte pair)=>(pair&15)<=8 && (pair>>4)<=9;

    // SFU2 uses separate operations for colors and assignments. A legacy
    // assignment error still has 22 actions and cannot authorize a color write.
    internal static WireRecord Request(uint nonce,FootswitchColors? before=null,byte[]? pairs=null)
    {
        if(nonce==0 || (before==null)!=(pairs==null))throw new ArgumentException();
        var request=SceneFootswitchProtocol.Request(nonce,wide:true);
        var b=request.Value;
        b[2]=before==null?Get:Set;
        if(before==null)return request;
        if(before.Status!=0 || before.Pairs.Length!=Count || Crc32.Compute(before.Pairs)!=before.Revision ||
           pairs!.Length!=Count)throw new InvalidDataException("LED colors are unavailable.");
        for(int i=0;i<Count;i++)
        {
            // Automatic OFF can only be preserved in the same position.
            if(!Valid(pairs[i]) || (pairs[i]>>4)==9 && (before.Pairs[i]>>4)!=9)
                throw new ArgumentOutOfRangeException(nameof(pairs));
        }
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16),before.Revision);
        pairs.CopyTo(b,20);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(28),Crc32.Compute(b.AsSpan(0,28)));
        return request;
    }

    internal static FootswitchColors? Decode(WireRecord reply,WireRecord request)
    {
        var b=reply.Value;
        if(reply.Type!=0x1009 || b.Length!=48 || !b.AsSpan(0,13).SequenceEqual(request.Value.AsSpan(0,13)))return null;
        if(b[14]==22 && request.Value[2]==Get)
        {
            var legacy=SceneFootswitchProtocol.Decode(reply,BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8)),Get);
            if(legacy?.Status is 1 or 2)return null;
        }
        var pairs=b[20..28];
        uint revision=BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(16));
        if(b[13]>4 || b[14]!=Count || b[15]!=8 || b.AsSpan(28,19).ContainsAnyExcept((byte)0) ||
           ((0x09+0x10+48+b.Sum(v=>(int)v))&255)!=0 || Crc32.Compute(pairs)!=revision || !pairs.All(Valid))
            throw new InvalidDataException(Text("Invalid LED color reply.","Respuesta de colores LED inválida."));
        return new(pairs,revision,b[13]);
    }

    static async Task<FootswitchColors?> Exchange(FootswitchColors? before=null,byte[]? pairs=null)
    {
        var request=Request((uint)Random.Shared.Next(1,int.MaxValue),before,pairs);
        bool Match(WireRecord r)=>r.Type==request.Type && r.Value.Length==48 &&
            r.Value.AsSpan(0,13).SequenceEqual(request.Value.AsSpan(0,13));
        var response=await DeviceMidi.ExchangeAsync(0x11,[request],rs=>rs.Any(Match),before==null?1500:4500);
        if(response.CleanupErrors.Count!=0)throw new IOException("MIDI cleanup failed.");
        var matches=response.Records.Where(Match).ToArray();
        if(matches.Length!=1)throw new InvalidDataException(Text("Missing or ambiguous LED color reply.","Respuesta de colores LED ausente o ambigua."));
        return Decode(matches[0],request);
    }

    internal static async Task<FootswitchColors?> ReadAsync()
    {
        await DeviceMidi.OperationGate.WaitAsync();
        try{return await Exchange();}
        finally{DeviceMidi.OperationGate.Release();}
    }

    internal static async Task<FootswitchColors> ApplyAsync(FootswitchColors before,byte[] draft)
    {
        var target=draft.ToArray();
        _=Request(1,before,target);
        await DeviceMidi.OperationGate.WaitAsync();
        try
        {
            var current=await Exchange();
            if(current is not {Status:0} || !before.Pairs.SequenceEqual(current.Pairs))
                throw new IOException(Text("LED colors changed or are busy. Read the pedal again.","Los colores LED cambiaron o están en uso. Vuelve a leer la pedalera."));
            if(current.Pairs.SequenceEqual(target))return current;
            string path=Path.Combine(AppPaths.Backups,$"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-led-colors-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path,"before.json"),JsonSerializer.Serialize(new{before,target}));
            // Only one persistent request. Never resend on timeout or a lost reply.
            var ack=await Exchange(current,target)??throw new IOException(Text("No LED acknowledgement.","Sin confirmación de los LED."));
            EditorAuditLog.Supplement(Path.Combine(path,"ack.json"),ack);
            if(ack is not {Status:0} || !target.SequenceEqual(ack.Pairs))
                throw new IOException(Text("LED colors not confirmed. Close LED Colors on the pedal and read again.","Colores sin confirmar. Cierra LED Colors en la pedalera y vuelve a leerla."));
            var fresh=await Exchange();
            if(fresh is not {Status:0} || !target.SequenceEqual(fresh.Pairs))
                throw new IOException(Text("LED color readback differs. Read again before retrying.","La lectura de colores LED no coincide. Vuelve a leer antes de reintentar."));
            EditorAuditLog.Supplement(Path.Combine(path,"verified.json"),fresh);
            return fresh;
        }
        finally{DeviceMidi.OperationGate.Release();}
    }
}
