using System.IO;
using System.IO.Compression;
namespace GameSaveCloud;
internal static class CoreTests
{
    sealed class FakeCloud:ICloud
    {
        CloudFile? file;int rev;
        public Task<CloudFile?> Read(string path)=>Task.FromResult(file);
        public Task<string> Write(string path,byte[] bytes,string? expected){if(file?.Revision!=expected)throw new IOException("CAS conflict");string r=(++rev).ToString();file=new(bytes,r);return Task.FromResult(r);}
    }
    static void Check(bool value,string label){if(!value)throw new IOException("Prueba fallida: "+label);}
    internal static async Task Run(string output)
    {
        if(Environment.GetEnvironmentVariable("GAMESAVECLOUD_TEST_ROOT") is not string root)throw new IOException("Solo se permite en carpeta aislada.");
        Directory.CreateDirectory(root);
        var fixture=Path.Combine(Path.GetDirectoryName(root)!,"fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(fixture);
        var p=Directory.CreateDirectory(Path.Combine(fixture,"PC")).FullName;var q=Directory.CreateDirectory(Path.Combine(fixture,"Ally")).FullName;
        string id=Store.GameId("Game fixture");
        var a=new GameEntry{Name="Game fixture",Id=id,Folder=p};var b=new GameEntry{Name=a.Name,Id=id,Folder=q};
        var pc=new Settings{Account="fake",Device="PC",Games=[a]};var deck=new Settings{Account="fake",Device="Ally",Games=[b]};var cloud=new FakeCloud();
        File.WriteAllText(Path.Combine(p,"slot.sav"),"version one");
        var first=await SaveEngine.Inspect(cloud,a,pc);Check(first.Decision=="upload","initial upload");await SaveEngine.Apply(cloud,a,pc,first);
        var down=await SaveEngine.Inspect(cloud,b,deck);Check(down.Decision=="download","empty second device");await SaveEngine.Apply(cloud,b,deck,down);Check(File.ReadAllText(Path.Combine(q,"slot.sav"))=="version one","restore");
        Check((await SaveEngine.Inspect(cloud,b,deck)).Decision=="same","matching hashes");
        File.WriteAllText(Path.Combine(p,"slot.sav"),"PC changed");File.WriteAllText(Path.Combine(q,"slot.sav"),"Ally changed");
        var sa=await SaveEngine.Inspect(cloud,a,pc);var sb=await SaveEngine.Inspect(cloud,b,deck);await SaveEngine.Apply(cloud,a,pc,sa);
        try{await SaveEngine.Apply(cloud,b,deck,sb);throw new Exception("CAS failed");}catch(IOException e)when(e.Message=="CAS conflict"){}
        var conflict=await SaveEngine.Inspect(cloud,b,deck);Check(conflict.Decision=="conflict","conflict detected");Check(File.ReadAllText(Path.Combine(q,"slot.sav"))=="Ally changed","local untouched");await SaveEngine.Apply(cloud,b,deck,conflict,"download");Check(File.ReadAllText(Path.Combine(q,"slot.sav"))=="PC changed","manual restore");
        Check(Directory.GetFiles(Path.Combine(root,"Backups",id)).Length>=4,"local backups");
        var snap=SaveEngine.Capture(a,pc);Check(SaveEngine.Decode(snap.Bytes,id).Info.Hash==snap.Info.Hash,"zip integrity");
        using var mem=new MemoryStream();mem.Write(snap.Bytes);mem.Position=0;using(var z=new ZipArchive(mem,ZipArchiveMode.Update,true)){using var w=new StreamWriter(z.CreateEntry("saves/../escape").Open());w.Write("bad");}
        try{SaveEngine.Decode(mem.ToArray(),id);throw new Exception("Unsafe zip accepted");}catch(IOException){}
        var secret=Secrets.Protect("fake-refresh-token");Check(!secret.Contains("fake-refresh-token")&&Secrets.Unprotect(secret)=="fake-refresh-token","DPAPI");
        Check(Dropbox.Authorize("fixturekey").Url.Contains("code_challenge_method=S256"),"OAuth PKCE");
        File.WriteAllText(output,"OK: subida inicial, segundo dispositivo, hash, conflicto CAS, resolución manual, copias, ZIP inseguro rechazado, DPAPI, PKCE.");
    }
}
