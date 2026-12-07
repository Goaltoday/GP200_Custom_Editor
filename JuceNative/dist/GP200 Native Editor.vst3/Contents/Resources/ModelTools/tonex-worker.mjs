import fs from 'node:fs';
import {txParse,txPrepareModel} from './tonex-codec.mjs';
import {inspectPackage,compatible} from './fxlab-package.mjs';

const [mode,input,indexText,output] = process.argv.slice(2);
const result = value => {
  const json=JSON.stringify(value)+'\n';
  if(mode==='inspect'||mode==='fx-inspect'){
    if(!indexText)throw Error('Missing result path.');
    fs.writeFileSync(indexText,json);
    process.stdout.write('OK\n');
  }else process.stdout.write(json);
};
try {
  if (mode==='fx-inspect') {
    if (!input) throw Error('Missing FXL1 package.');
    const bytes=new Uint8Array(fs.readFileSync(input));
    const info=inspectPackage(bytes);
    const targets=JSON.parse(fs.readFileSync(new URL('./fxlab-targets.json',import.meta.url),'utf8'));
    result({info,targets:compatible(info,targets)});
  } else {
   if (!['inspect','prepare'].includes(mode) || !input) throw Error('Invalid TONEX worker request.');
   const captures=txParse(new Uint8Array(fs.readFileSync(input)));
   if (mode==='inspect') {
    result(captures.map((capture,index)=>({index,name:capture.name,version:capture.version})));
   } else {
    const index=Number(indexText);
    if (!Number.isInteger(index)||index<0||index>=captures.length||!output) throw Error('Invalid capture selection.');
    const prepared=txPrepareModel(captures[index].weights);
    if (prepared.length!==33728) throw Error('Unexpected prepared model size.');
    fs.writeFileSync(output,prepared);
    process.stdout.write(JSON.stringify({index,name:captures[index].name,bytes:prepared.length})+'\n');
   }
  }
} catch(error) {
  process.stderr.write(String(error?.message||error)+'\n');
  process.exitCode=1;
}
