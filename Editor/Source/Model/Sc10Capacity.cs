namespace Gp200.Replica;
internal static class Sc10Capacity
{
    // Estimate only the size required for an eight-Scene transfer.
    internal static int WideSize(Mx42SceneSnapshot bank)
    {
        var data=bank.ToBytes();
        var offsets=(from m in Enumerable.Range(0,11) from i in Enumerable.Range(0,15)
            where (bank.Mask(m)&(1<<i))!=0 select 60*m+4*i).ToArray();
        int[] Row(int at)=>offsets.Select(o=>System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at+o))).ToArray();
        var rows=new List<int[]>{Row(bank.BaseWords)};
        int total=82;
        for(int a=0;a<8;a++)
        {
            var row=Row(SceneLayout.SceneAt(a));
            int Cost(int[] prior,bool compact)
            {
                int size=0;
                for(int i=0;i<row.Length;)
                {
                    if(row[i]==prior[i]){
                        int until=Math.Min(row.Length,i+(compact?14:54));
                        while(i<until&&row[i]==prior[i])i++;
                        size++;continue;
                    }
                    int bits=row[i++];float v=BitConverter.Int32BitsToSingle(bits);
                    if(bits==0||v is >=1 and <=200&&v==(int)v)size++;
                    else if(compact&&v is >=0.125f and <512&&v*8==(int)(v*8))size+=2;
                    else if(compact&&((bits>>24)&127) is >=60 and <72)size+=4;
                    else size+=5;
                }
                return size;
            }
            total+=1+rows.Min(r=>Math.Min(Cost(r,false),Cost(r,true)));rows.Add(row);
        }
        return total;
    }
    // Same greedy lossless codec as persist.inc: reference runs precede small
    // integer literals; raw float words cost five bytes. No firmware encoder runs.
    internal static int Estimate(PresetDocument p,IReadOnlyList<PresetDocument> scenes)
    {
        if(scenes.Count==0)return 0;if(scenes.Count!=4)throw new InvalidDataException("SC10 requires four Scenes.");var catalog=CatalogRuntime.Current;var indices=new List<(int module,int slot)>();
        for(int m=0;m<11;m++)
        {
            catalog.RequireParameters(m,p.GetEffect(m).Code);var a=catalog.Find(m,p.GetEffect(m).Code)!;
            foreach(int s in a.Parameters.Select(x=>x.Slot).Concat(m==10?new[]{13,14}:Array.Empty<int>()).Distinct().Order())indices.Add((m,s));
        }
        int Word(PresetDocument d,int i){var x=indices[i];return BitConverter.SingleToInt32Bits(d.GetEffect(x.module).Parameters[x.slot]);}
        int size=74;
        for(int a=0;a<4;a++)for(int i=0;i<indices.Count;)
        {
            int run=0;while(i+run<indices.Count&&run<255&&Word(scenes[a],i+run)==Word(a==0?p:scenes[0],i+run))run++;
            if(run>0){size+=2;i+=run;continue;}
            int word=Word(scenes[a],i);bool small=Enumerable.Range(0,201).Any(n=>BitConverter.SingleToInt32Bits((float)n)==word);size+=small?1:5;i++;
        }
        return size;
    }
}
