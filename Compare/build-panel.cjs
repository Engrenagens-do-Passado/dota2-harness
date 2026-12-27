'use strict';
// Compile the same evidence renderer used in the Heldota calibration panel.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const root=process.env.HELDOTA_ROOT||'C:/dev/heldota';
const web=path.join(root,'src/Heldota.Viewer/web');
const source=fs.readFileSync(path.join(web,'src/calibration-evidence.ts'),'utf8');
const ts=require(path.join(web,'node_modules/typescript'));
const built=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.ES2022,target:ts.ScriptTarget.ES2022},reportDiagnostics:true});
if(built.diagnostics.length||!built.outputText.includes('export function renderEvidenceGallery'))throw Error('Review Heldota interface before rebuilding');
const hash=crypto.createHash('sha256').update(source).digest('hex');
const target=path.join(__dirname,'../artifacts/calibration-evidence.js');
fs.writeFileSync(target,'// Heldota.Viewer/web/src/calibration-evidence.ts · '+hash+'\n'+built.outputText);
console.log('Calibration panel · '+hash);
