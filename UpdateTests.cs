using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
namespace GameSaveCloud;
internal static class UpdateTests
{
    internal static void Run(string result)
    {
        if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GAMESAVECLOUD_TEST_ROOT")))throw new InvalidOperationException("Usa una carpeta de pruebas.");
        string root=Path.Combine(Store.Root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        string tag="v"+LauncherUpdates.Current.ToString(3);
        string zip=Path.Combine(root,"fixture.zip");
        using(var z=ZipFile.Open(zip,ZipArchiveMode.Create))
        {
            foreach(var name in LauncherUpdates.Files)z.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory,name),"GameSave-Cloud-"+tag+"/"+name);
            using var w=new StreamWriter(z.CreateEntry("../never-extract.txt").Open());w.Write("ignored");
        }
        string hash;using(var f=File.OpenRead(zip))hash=Convert.ToHexString(SHA256.HashData(f));
        string json=JsonSerializer.Serialize(new{draft=false,prerelease=false,tag_name=tag,assets=new[]{new{name="GameSave-Cloud-Windows-"+tag+".zip",browser_download_url=$"https://github.com/{LauncherUpdates.Repository}/releases/download/{tag}/GameSave-Cloud-Windows-{tag}.zip",size=new FileInfo(zip).Length,digest="sha256:"+hash.ToLowerInvariant()}}});
        var release=LauncherUpdates.Parse(json,new Version(0,0,0,0))??throw new IOException("No detecta la actualización.");
        if(LauncherUpdates.Parse(json,LauncherUpdates.Current)!=null)throw new IOException("Acepta la misma versión.");
        try{LauncherUpdates.Parse(json.Replace("sha256:","md5:"),new Version(0,0,0,0));throw new Exception("Acepta digest incorrecto.");}catch(InvalidDataException){}
        string verified=Path.Combine(root,"verified");
        try{LauncherUpdates.Extract(zip,verified,tag,new string('0',64));throw new Exception("Acepta hash incorrecto.");}catch(InvalidDataException){}
        LauncherUpdates.Extract(zip,verified,tag,hash);
        if(Directory.GetFiles(verified).Length!=4||File.Exists(Path.Combine(root,"never-extract.txt")))throw new IOException("Extracción no limitada.");
        string target=Path.Combine(root,"installed");Directory.CreateDirectory(target);
        foreach(var name in LauncherUpdates.Files)File.WriteAllText(Path.Combine(target,name),"old");
        File.WriteAllText(Path.Combine(target,"games.json"),"local");
        try{LauncherUpdates.ReplaceFiles(target,verified,Path.Combine(root,"backup-failure"),i=>{if(i==2)throw new IOException("Fallo simulado");});throw new Exception("No simula el fallo.");}catch(IOException e)when(e.Message=="Fallo simulado"){}
        if(LauncherUpdates.Files.Any(n=>File.ReadAllText(Path.Combine(target,n))!="old"))throw new IOException("Rollback incorrecto.");
        LauncherUpdates.ReplaceFiles(target,verified,Path.Combine(root,"backup-success"));
        if(File.ReadAllText(Path.Combine(target,"games.json"))!="local")throw new IOException("Se modificó configuración ajena.");
        foreach(var n in LauncherUpdates.Files)if(!File.ReadAllBytes(Path.Combine(target,n)).SequenceEqual(File.ReadAllBytes(Path.Combine(verified,n))))throw new IOException("Sustitución incorrecta.");
        File.WriteAllText(result,"OK: detección de versión nueva, rechazo de misma versión y digest inválido, SHA-256, extracción limitada, sustitución y rollback; configuración intacta.");
    }
}


