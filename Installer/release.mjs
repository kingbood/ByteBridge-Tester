import {createHash} from "node:crypto"
import {readFileSync,writeFileSync} from "node:fs"
const version=readFileSync("Tester/Tester.csproj","utf8").match(/<Version>(\d+\.\d+\.\d+)<\/Version>/)[1]
if(!readFileSync("Installer/setup.nsi","utf8").includes('VIProductVersion "'+version+'.0"'))throw Error("Installer version mismatch")
writeFileSync("out/tester-release.json",JSON.stringify({version,origin:new URL(process.argv[2]||"http://127.0.0.1:39141/").origin,sha256:createHash("sha256").update(readFileSync("out/ByteBridge-Setup.exe")).digest("hex")})+"\n")
