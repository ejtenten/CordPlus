// Author-side only. Type-check a local project and emit one installable script.
// The bundler does not load or execute project code, plugins or tsconfig files.
const fs = require("node:fs");
const path = require("node:path");
const {createRequire} = require("node:module");
const [project, output] = process.argv.slice(2);
if (!project || !output || !output.endsWith(".plugin.js"))
    throw Error("Usage: node tools/plugin-build.cjs project output.plugin.js");
const root = fs.realpathSync(project);
const ts = process.env.CORDPLUS_TYPESCRIPT ? require(path.resolve(process.env.CORDPLUS_TYPESCRIPT))
    : createRequire(path.join(root,"manifest.json"))("typescript");
function local(file) {
    const name = fs.realpathSync(path.resolve(root,file));
    if (!name.startsWith(root+path.sep) || !fs.statSync(name).isFile())
        throw Error("Expected a project file: "+file);
    return name;
}
const manifest = JSON.parse(fs.readFileSync(local("manifest.json"),"utf8"));
if (manifest.requires != null) throw Error("This client does not support @requires.");
const header = ["id","name","author","version","description","permissions","domains"]
    .filter(k=>k !== "domains" || manifest[k])
    .map(k=>{
        const item = manifest[k];
        const text = Array.isArray(item) ? item.join(",") : item;
        if (typeof text!=="string" || !text || /[\r\n\0]/.test(text)) throw Error("Invalid "+k);
        return "// @"+k+" "+text;
    }).join("\n");
const assets = Object.create(null);
for (const [name,rel] of Object.entries(manifest.assets || {})) {
    const data = fs.readFileSync(local(rel));
    assets[name] = /\.(png|jpe?g|webp|gif)$/i.test(rel)
        ? "data:image/"+path.extname(rel).slice(1).toLowerCase().replace(/^jpg$/,"jpeg")+";base64,"+data.toString("base64")
        : new TextDecoder("utf-8",{fatal:true}).decode(data);
}
const entry = local(manifest.entry || "index.ts");
const options = {
    strict:true, allowJs:true, checkJs:false, noEmitOnError:true, types:[],
    rootDir:root, outDir:path.join(root,".compiled"), lib:["lib.es2017.d.ts"],
    target:ts.ScriptTarget.ES2015,module:ts.ModuleKind.CommonJS,moduleResolution:ts.ModuleResolutionKind.Node10
};
const types = path.resolve(__dirname,"../examples/cordplus.d.ts");
const program = ts.createProgram([types,entry],options);
const modules = new Map();
const files = program.getSourceFiles().filter(f=>!f.isDeclarationFile);
for (const f of files) modules.set(local(f.fileName),modules.size);
const compiled = [];
const result = program.emit(undefined,(name,js,bom,report,files)=>{
    if (!name.endsWith(".js")) return;
    const source = program.getSourceFile(files[0].fileName);
    const deps = Object.create(null);
    function walk(node) {
        const ref = node.moduleSpecifier;
        if (ref && ts.isStringLiteral(ref)) {
            if (!ref.text.startsWith(".")) throw Error("Use relative imports: "+ref.text);
            const target = ts.resolveModuleName(ref.text,source.fileName,options,ts.sys).resolvedModule;
            if (target && !target.resolvedFileName.endsWith(".d.ts"))
                deps[ref.text] = modules.get(local(target.resolvedFileName));
        }
        ts.forEachChild(node,walk);
    }
    walk(source);
    compiled[modules.get(local(source.fileName))] = "[function(exports,require){\n"+js+"\n},"+JSON.stringify(deps)+"]";
});
const errors = ts.getPreEmitDiagnostics(program);
if (result.emitSkipped || errors.length)
    throw Error(ts.formatDiagnostics(errors.length?errors:result.diagnostics,{
        getCanonicalFileName:f=>f,getCurrentDirectory:()=>root,getNewLine:()=>"\n"
    }));
const bundle = [
    header,"","(function(){",
    "const assets = Object.freeze("+JSON.stringify(assets).replace(/\u2028/g,"\\u2028").replace(/\u2029/g,"\\u2029")+");",
    "const modules = ["+compiled.join(",\n")+"], cache = [];",
    "function load(i){",
    "    if(typeof i !== 'number' || !modules[i]) throw Error('Unknown local module');",
    "    if(!cache[i]) { const pair=modules[i]; cache[i]={}; pair[0](cache[i],key=>load(pair[1][key])); }",
    "    return cache[i];",
    "}",
    "load("+modules.get(entry)+");","})();",""
].join("\n");
if (Buffer.byteLength(bundle)>1048576) throw Error("Plugin exceeds 1 MiB");
fs.mkdirSync(path.dirname(output),{recursive:true});
fs.writeFileSync(output,bundle);
console.log("Built "+output+" ("+modules.size+" modules)");
