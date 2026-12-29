using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace GameSaveCloud;

internal record LauncherRelease(string Tag, Version Version, Uri Download, string Hash, long Size);
internal record UpdatePlan(int Parent, string Target, string Tag, string Hash);
internal static class LauncherUpdates
{
    // Public distribution endpoint; no Dropbox or GitHub credentials are used.
    internal const string Repository = "raspberrypiretroo/GameSave-Cloud";
    internal static readonly string[] Files = ["GameSaveCloud.exe","GameSaveCloud.dll","GameSaveCloud.deps.json","GameSaveCloud.runtimeconfig.json"];
    const long Limit = 100L * 1024 * 1024;
    internal static Version Current => Assembly.GetExecutingAssembly().GetName().Version!;

    static HttpClient Client()
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(45) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GameSaveCloud/" + Current.ToString(3));
        return c;
    }
    static Version TagVersion(string tag)
    {
        if (!tag.StartsWith("v") || !Version.TryParse(tag[1..], out var v) || v.Build < 0 || v.Revision != -1 || tag != "v" + v.ToString(3))
            throw new InvalidDataException("La versión publicada no es válida.");
        return new Version(v.Major,v.Minor,v.Build,0);
    }
    internal static LauncherRelease? Parse(string json, Version installed)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()) return null;
        string tag = r.GetProperty("tag_name").GetString()!;
        var v = TagVersion(tag);
        if (v <= installed) return null;
        string name = "GameSave-Cloud-Windows-" + tag + ".zip";
        string expected = $"https://github.com/{Repository}/releases/download/{tag}/{name}";
        foreach(var asset in r.GetProperty("assets").EnumerateArray())
        {
            if(asset.GetProperty("name").GetString() != name) continue;
            var url = asset.GetProperty("browser_download_url").GetString();
            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.TryGetProperty("digest",out var d) && d.ValueKind==JsonValueKind.String ? d.GetString() : null;
            if(url!=expected || size<=0 || size>Limit || digest is null || !digest.StartsWith("sha256:") || digest.Length!=71 || !digest[7..].All(Uri.IsHexDigit))
                throw new InvalidDataException("El archivo de actualización no tiene una verificación SHA-256 válida.");
            return new(tag,v,new Uri(expected),digest[7..],size);
        }
        throw new InvalidDataException("La versión publicada no incluye el paquete de Windows.");
    }
    internal static async Task<LauncherRelease?> Check()
    {
        using var c=Client();
        using var resp=await c.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
        if(resp.StatusCode==HttpStatusCode.NotFound) throw new InvalidOperationException("Todavía no hay una versión pública disponible en el repositorio.");
        resp.EnsureSuccessStatusCode();
        return Parse(await resp.Content.ReadAsStringAsync(),Current);
    }
    static bool Allowed(Uri u) => u.Scheme=="https" && u.IsDefaultPort && string.IsNullOrEmpty(u.UserInfo) &&
        (u.Host=="github.com"||u.Host=="release-assets.githubusercontent.com"||u.Host=="objects.githubusercontent.com"||u.Host=="github-releases.githubusercontent.com");
    static async Task Download(LauncherRelease release,string path)
    {
        using var c=Client();
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        Uri url=release.Download;
        for(int i=0;i<5;i++)
        {
            if(!Allowed(url))throw new InvalidDataException("Dirección de descarga no autorizada.");
            using var response=await c.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
            if((int)response.StatusCode is >=300 and <400)
            { var location=response.Headers.Location??throw new IOException("Redirección sin dirección.");url=location.IsAbsoluteUri?location:new Uri(url,location);continue; }
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is long n && n!=release.Size)throw new IOException("Tamaño de descarga incorrecto.");
            using var input=await response.Content.ReadAsStreamAsync(cancel.Token);
            using var output=File.Create(path);
            byte[] buf=new byte[65536];long total=0;int read;
            while((read=await input.ReadAsync(buf,cancel.Token))>0){total+=read;if(total>release.Size)throw new IOException("Descarga demasiado grande.");await output.WriteAsync(buf.AsMemory(0,read),cancel.Token);}
            if(total!=release.Size)throw new IOException("Descarga incompleta.");
            return;
        }
        throw new IOException("Demasiadas redirecciones.");
    }
    static void CheckHash(string zip,string expected)
    {
        using var input=File.OpenRead(zip);
        if(!Convert.ToHexString(SHA256.HashData(input)).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("La suma SHA-256 no coincide. No se instalará nada.");
    }
    internal static void Extract(string zip,string dest,string tag,string hash)
    {
        CheckHash(zip,hash);
        string prefix="GameSave-Cloud-"+tag+"/";
        using var archive=ZipFile.OpenRead(zip);
        Directory.CreateDirectory(dest);
        foreach(string name in Files)
        {
            var entries=archive.Entries.Where(x=>x.FullName==prefix+name).ToArray();
            if(entries.Length!=1||entries[0].Length<=0||entries[0].Length>Limit)throw new InvalidDataException("Paquete incompleto o incorrecto: "+name);
            entries[0].ExtractToFile(Path.Combine(dest,name),true);
        }
        string version=FileVersionInfo.GetVersionInfo(Path.Combine(dest,Files[1])).FileVersion??"";
        if(!Version.TryParse(version,out var actual)||actual!=TagVersion(tag))throw new InvalidDataException("La versión del archivo no coincide con la publicada.");
    }
    internal static async Task Prepare(LauncherRelease release)
    {
        string target=Path.GetFullPath(AppContext.BaseDirectory);
        string stage=Path.Combine(Store.Root,"Updates",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        string zip=Path.Combine(stage,"package.zip");
        await Download(release,zip);
        Extract(zip,Path.Combine(stage,"new"),release.Tag,release.Hash);
        string helper=Path.Combine(stage,"helper");
        Directory.CreateDirectory(helper);
        foreach(string name in Files)File.Copy(Path.Combine(target,name),Path.Combine(helper,name));
        // Verify that the installation folder is writable before closing the original.
        string probe=Path.Combine(target,".gamesave-update-"+Guid.NewGuid().ToString("N"));
        using(File.Create(probe,1,FileOptions.DeleteOnClose)){}
        var plan=new UpdatePlan(Environment.ProcessId,target,release.Tag,release.Hash);
        string planPath=Path.Combine(stage,"plan.json");
        File.WriteAllText(planPath,JsonSerializer.Serialize(plan));
        var psi=new ProcessStartInfo(Path.Combine(helper,Files[0])){UseShellExecute=false,WorkingDirectory=helper};
        psi.ArgumentList.Add("--apply-update");psi.ArgumentList.Add(planPath);
        using var process=Process.Start(psi)??throw new IOException("No se pudo iniciar el actualizador.");
    }
    internal static void ReplaceFiles(string target,string source,string backup,Action<int>? testHook=null)
    {
        Directory.CreateDirectory(backup);
        foreach(string name in Files)
        {
            string dest=Path.Combine(target,name);
            if(!File.Exists(dest)||(File.GetAttributes(dest)&FileAttributes.ReparsePoint)!=0)throw new IOException("Instalación no válida: "+name);
            File.Copy(dest,Path.Combine(backup,name));
        }
        var changed=new List<string>();
        try
        {
            int i=0;
            foreach(string name in Files)
            {
                testHook?.Invoke(i++);
                string dest=Path.Combine(target,name);
                string temp=dest+".update-"+Guid.NewGuid().ToString("N");
                try{File.Copy(Path.Combine(source,name),temp);File.Move(temp,dest,true);changed.Add(name);}
                finally{if(File.Exists(temp))File.Delete(temp);}
            }
        }
        catch
        {
            var errors=new List<Exception>();
            foreach(string name in changed)
            {
                try{File.Copy(Path.Combine(backup,name),Path.Combine(target,name),true);}
                catch(Exception e){errors.Add(e);}
            }
            if(errors.Count>0)throw new IOException("No se pudo restaurar por completo. Copia de seguridad: "+backup,new AggregateException(errors));
            throw;
        }
    }
    internal static async Task Apply(string planPath)
    {
        string stage=Path.GetDirectoryName(Path.GetFullPath(planPath))!;
        string expectedHelper=Path.GetFullPath(Path.Combine(stage,"helper")).TrimEnd(Path.DirectorySeparatorChar);
        if(!string.Equals(expectedHelper,Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Ruta de actualizador incorrecta.");
        var p=JsonSerializer.Deserialize<UpdatePlan>(File.ReadAllText(planPath))??throw new IOException("Plan inválido.");
        if(TagVersion(p.Tag)<=Current)throw new IOException("No se permite instalar una versión anterior.");
        if(Path.GetFullPath(p.Target).TrimEnd(Path.DirectorySeparatorChar).Equals(expectedHelper,StringComparison.OrdinalIgnoreCase))throw new IOException("Destino incorrecto.");
        try{using var parent=Process.GetProcessById(p.Parent);using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));await parent.WaitForExitAsync(timeout.Token);}
        catch(ArgumentException){}
        // Acquire the same instance mutex before touching any installed files.
        using var mutex=new Mutex(false,@"Local\GameSaveCloud-v1");
        bool acquired=false;
        try
        {
            try{acquired=mutex.WaitOne(TimeSpan.FromSeconds(10));}catch(AbandonedMutexException){acquired=true;}
            if(!acquired)throw new IOException("El Launcher sigue abierto.");
            string source=Path.Combine(stage,"verified");
            Extract(Path.Combine(stage,"package.zip"),source,p.Tag,p.Hash);
            ReplaceFiles(p.Target,source,Path.Combine(stage,"backup"));
            File.WriteAllText(Path.Combine(stage,"result.txt"),"Actualizado a "+p.Tag);
        }
        finally{if(acquired)mutex.ReleaseMutex();}
        Process.Start(new ProcessStartInfo(Path.Combine(p.Target,Files[0])){UseShellExecute=true,WorkingDirectory=p.Target});
    }
}


