using System.Buffers.Binary;

namespace Gp200.Replica;

internal static class FxLabService
{
    internal delegate Task<Mx42Reply> Request(byte op,uint revision=0,uint a=0,uint b=0,byte[]? data=null);
    static Task<Mx42Reply> Send(byte op,uint revision,uint a,uint b,byte[]? data)=>
        Mx42Integration.Request(6,op,revision,a,b,data);
    static IOException Rejected(byte op,ushort status)=>new($"FX Lab {op} ({status}) · "+(status switch
    {
        2=>"Invalid request or stale selection.",
        4=>"Device busy or destination in use, including bypassed blocks.",
        5=>"Package, revision or size rejected.",
        8=>"Storage or profile unavailable.",
        9=>"Write verification failed. Check the pedal before continuing.",
        _=>"Device rejected the request."
    }));
    static async Task<Mx42Reply> Require(Task<Mx42Reply> request,byte op,int length=0)
    {
        var r=await request;
        if(r.Status!=0)throw Rejected(op,r.Status);
        if(r.Payload.Length!=length)throw new InvalidDataException("Unexpected FX Lab response length.");
        return r;
    }
    static async Task<Mx42Reply> Storage(Request send)
    {
        var r=await Require(send(7),7,4);
        if(BinaryPrimitives.ReadUInt32LittleEndian(r.Payload)!=0x33505846||r.Arg0>124)
            throw new NotSupportedException("Incompatible FX Lab storage profile.");
        return r;
    }
    static async Task<Mx42Reply> Info(Request send)
    {
        var r=await Require(send(0),0,32);
        if(r.Arg0!=FxPackage.Limit)throw new NotSupportedException("Incompatible FX Lab package limit.");
        return r;
    }
    static async Task<IReadOnlyList<FxDestination>> Scan(DeviceSession session)
    {
        if(!await Mx42Integration.Probe()||!Mx42Integration.Supports(Mx42Capability.PresetAdmission))
            throw new NotSupportedException("Connect a GP-200 with compatible Custom firmware.");
        var catalog=session.Catalog;
        await catalog.DiscoverFx();
        if(!catalog.Fx.SupportsLoad)throw new NotSupportedException("Compatible FX Lab catalog unavailable.");
        if((await Info(Send)).Arg1!=0)throw new IOException("FX Lab already has a staged package.");
        await Storage(Send);
        await Mx42Integration.ReadCabMap(catalog);
        var active=await new BankService(session).ActiveAsync();
        await catalog.Fx.Check((op,r,a,b)=>Send(op,r,a,b,null));
        return catalog.FxDestinations(active);
    }
    internal static async Task<IReadOnlyList<FxDestination>> Read()
    {
        await DeviceMidi.OperationGate.WaitAsync();
        try
        {
            var device=new DeviceSession();
            using var scope=device.Enter();
            return await Scan(device);
        }
        finally{DeviceMidi.OperationGate.Release();}
    }
    internal static async Task Install(FxPackage package,FxDestination selected,Action<int> progress)
    {
        await DeviceMidi.OperationGate.WaitAsync();
        try
        {
            var device=new DeviceSession();
            using var scope=device.Enter();
            var fresh=await Scan(device);
            await Transfer(Send,device.MaxChunk,package,selected,fresh,progress);
        }
        finally{DeviceMidi.OperationGate.Release();}
    }

    // One user confirmation authorizes one save to one freshly checked destination.
    internal static async Task Transfer(Request send,int maxChunk,FxPackage package,FxDestination target,
        IReadOnlyList<FxDestination> fresh,Action<int> progress)
    {
        if(target.InUse||target.Disabled||!target.Fits(package)||!fresh.Contains(target)||maxChunk is not (128 or 1024))
            throw new IOException("Destination unavailable or changed. Refresh FX Lab and choose again.");
        uint crc=package.Revision,size=(uint)package.Length;
        uint id=FxInventory.DirectId(target.Key,crc);
        if(fresh.Any(t=>t.CurrentId==id))
            throw new IOException("This effect ID is already installed. No write sent.");
        Task<Mx42Reply> Query(byte op,uint r,uint a,uint b)=>send(op,r,a,b);
        await FxInventory.VerifyTarget(Query,target);
        byte cleanup=0;
        try
        {
            var begin=await Require(send(1,crc,size),1);
            if(begin.Arg0!=size||begin.Arg1==0)throw new InvalidDataException("Unexpected FX Lab upload token.");
            cleanup=4;
            int at=0;
            while(at<package.Length)
            {
                var chunk=package.Chunk(at,maxChunk);
                var ack=await Require(send(2,crc,(uint)at,begin.Arg1,chunk),2);
                at+=chunk.Length;
                if(ack.Arg0!=at||ack.Arg1!=begin.Arg1)throw new InvalidDataException("FX Lab chunk acknowledgement mismatch.");
                progress(at);
            }
            cleanup=5;
            var valid=await Require(send(3,crc,0,begin.Arg1),3);
            if(valid.Revision!=crc||valid.Arg0!=size||valid.Arg1!=0)
                throw new InvalidDataException("FX Lab validation acknowledgement mismatch.");
            var stage=await Info(send);
            if(stage.Revision!=crc||stage.Arg1!=size||FxPackage.ReadName(stage.Payload)!=package.Name)
                throw new InvalidDataException("FX Lab staged package mismatch.");
            // From here a lost response may mean a completed write. Never replay it.
            cleanup=0;
            var save=await send(6,crc,target.Key);
            if(save.Status is 2 or 4 or 5 or 8)cleanup=5;
            if(save.Status!=0)throw Rejected(6,save.Status);
            uint generation=target.Generation==uint.MaxValue?1:target.Generation+1;
            if(save.Revision!=crc||save.Arg0!=size||save.Arg1!=generation||save.Payload.Length!=0)
                throw new InvalidDataException("FX Lab save acknowledgement mismatch.");
            var saved=await Storage(send);
            if(saved.Arg0!=target.Key||saved.Arg1!=crc||(await Info(send)).Arg1!=0)
                throw new InvalidDataException("FX Lab last save mismatch.");
            await FxInventory.VerifyTarget(Query,target,crc,generation,package.Name);
        }
        catch(Exception error)
        {
            if(cleanup==0)
            {
                if(error is InvalidDataException or IOException or TimeoutException)
                    throw new IOException("FX Lab unconfirmed. Refresh before continuing. "+error.Message,error);
                throw;
            }
            try{await Require(send(cleanup),cleanup);}
            catch(Exception release)
            {
                throw new IOException(error.Message+" FX Lab staging could not be released. "+release.Message,error);
            }
            throw;
        }
    }
}
