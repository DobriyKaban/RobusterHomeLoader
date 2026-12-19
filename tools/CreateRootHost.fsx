open System
open System.IO
open Microsoft.NET.HostModel.AppHost

let args = fsi.CommandLineArgs
if args.Length < 2 then failwith "Missing publish root path."
let outDir = Path.GetFullPath(args.[1])
let binDir = Path.Combine(outDir, "bin")
let dotnetRoot = Path.GetDirectoryName(typeof<obj>.Assembly.Location) |> Directory.GetParent |> fun d -> d.Parent.Parent.FullName
let apphost =
    Directory.GetDirectories(Path.Combine(dotnetRoot, "packs", "Microsoft.NETCore.App.Host.win-x64"))
    |> Array.sortDescending
    |> Array.collect (fun d -> [| Path.Combine(d, "runtimes", "win-x64", "native", "apphost.exe") |])
    |> Array.find File.Exists

HostWriter.CreateAppHost(
    apphost,
    Path.Combine(outDir, "RobusterHomeLoader.exe"),
    @"bin\Robuster.App.dll",
    true,
    Path.Combine(binDir, "Robuster.App.dll"),
    false,
    false,
    null)

