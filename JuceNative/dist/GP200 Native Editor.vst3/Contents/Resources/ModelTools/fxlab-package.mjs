function inspectPackage(bytes){
  const size=bytes.length;
  if(size<1080||size>57344)throw new Error('FXL1 size is outside the supported range.');
  const view=new DataView(bytes.buffer,bytes.byteOffset,size);
  const word=offset=>view.getUint32(offset,true);
  const state=word(8),code=word(28),link=0x37200,cls=word(40)-link;
  const extension=word(12),history=extension===0x10024?word(1036):0;
  if(word(0)!==0x314c5846||word(4)!==size||state<32||state>49152||
     (extension!==36&&extension!==0x10024)||word(20)!==size-16||word(24)!==1024||
     (extension===0x10024&&(history<32||history>2097152||history%32||code<44||word(1080)!==0x815ba000))||
     code<40||code>53248||code%4||size!==1040+code||
     word(1076)!==0x20212400||word(36)!==0x0400f001||
     word(44)!==link+1||word(48)!==link+11||word(68)!==0x0400f001||
     word(84)>15||cls<0||cls>code-8||
     word(1040+cls)!==0x73616c43||word(1044+cls)!==0x00535073)
    throw new Error('Unsupported FXL1 package or ABI.');
  let metadata=extension===0x10024?1020:1024;
  while(metadata&&bytes[16+metadata-1]===0)metadata--;
  metadata=Math.min(extension===0x10024?1020:1024,(metadata+4)&~3);
  const stored=Math.min(size,24+metadata+code);
  const base=16, count=word(base+68);
  const ascii=(offset,limit)=>{
    if(offset<76+24*count||offset>=1024)throw new Error('Invalid FXL1 label.');
    let end=offset;
    while(end<Math.min(1024,offset+limit)&&bytes[base+end])end++;
    if(end===offset||end===Math.min(1024,offset+limit))throw new Error('Invalid FXL1 label.');
    return new TextDecoder('ascii').decode(bytes.subarray(base+offset,base+end));
  };
  const name=ascii(word(base+56),32);
  const parameters=[];
  for(let i=0;i<count;i++){
    const at=base+76+24*i;
    parameters.push({index:i,name:ascii(word(at),24),min:view.getFloat32(at+4,true),
      max:view.getFloat32(at+8,true),step:view.getFloat32(at+12,true)});
  }
  return {size,state,code,history,stored,name,parameters};
}
function compatible(info,targets){return targets.filter(t=>info.stored<=t.span-16 && !(t.family===3&&t.index>=66&&t.index<=70));}

export {inspectPackage,compatible};
