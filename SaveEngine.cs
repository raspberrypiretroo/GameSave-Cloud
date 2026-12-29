using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace GameSaveCloud;

internal record SnapshotInfo(string Game,string Hash,string Device,string DeviceId,string Folder,DateTime Utc,int Count);
internal record SaveSnapshot(byte[] Bytes,SnapshotInfo Info);
internal record SyncState(SaveSnapshot Local,SaveSnapshot? Remote,string? Revision,string Decision);
internal static class SaveEngine
{
    internal const int MaxBytes=120*1024*1024;
    const int MaxFiles=10000;
    static string Full(string path)=>Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
    internal static void ValidateFolder(string path)
    {
        if(!ExplorerCore.IsSafeFolder(path))throw new IOException("Selecciona una carpeta local existente, sin enlaces ni red.");
        string p=Full(path);var forbidden=new[]{Path.GetPathRoot(p)!,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),Environment.GetFolderPath(Environment.SpecialFolder.Windows),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"AppData"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Saved Games"),Store.Root,AppContext.BaseDirectory};
        foreach(var f in forbidden.Where(x=>!string.IsNullOrWhiteSpace(x))){string r=Full(f);if(p.Equals(r,StringComparison.OrdinalIgnoreCase)||r.StartsWith(p+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Carpeta demasiado amplia o reservada. Selecciona solo el directorio de partidas.");}
        foreach(var r in new[]{Store.Root,AppContext.BaseDirectory,Environment.GetFolderPath(Environment.SpecialFolder.Windows),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)}.Where(x=>!string.IsNullOrWhiteSpace(x)))if(p.StartsWith(Full(r)+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Carpeta reservada.");
    }
    static List<string> Files(string dir)
    {
        var files=new List<string>();var queue=new Queue<string>();queue.Enqueue(dir);
        while(queue.Count>0){string d=queue.Dequeue();foreach(var path in Directory.EnumerateFileSystemEntries(d)){var a=File.GetAttributes(path);if((a&FileAttributes.ReparsePoint)!=0)throw new IOException("Hay un enlace dentro de la carpeta de guardado.");if((a&FileAttributes.Directory)!=0)queue.Enqueue(path);else{files.Add(path);if(files.Count>MaxFiles)throw new IOException("Demasiados archivos de guardado.");}}}
        return files.OrderBy(x=>Path.GetRelativePath(dir,x),StringComparer.Ordinal).ToList();
    }
    static string Canonical(IEnumerable<(string Name,byte[] Bytes)> files)
    {
        using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var (name,bytes) in files.OrderBy(x=>x.Name,StringComparer.Ordinal)){var n=Encoding.UTF8.GetBytes(name);h.AppendData(BitConverter.GetBytes(n.Length));h.AppendData(n);h.AppendData(BitConverter.GetBytes((long)bytes.Length));h.AppendData(SHA256.HashData(bytes));}
        return Convert.ToHexString(h.GetHashAndReset());
    }
    internal static SaveSnapshot Capture(GameEntry g,Settings s)
    {
        ValidateFolder(g.Folder);var files=new List<(string Name,byte[] Bytes)>();long total=0;
        foreach(string path in Files(g.Folder)){var fi=new FileInfo(path);long len=fi.Length;DateTime m=fi.LastWriteTimeUtc;if(len<0||total+len>MaxBytes)throw new IOException("La carpeta supera el límite de 120 MiB. Elige únicamente partidas.");byte[] bytes=File.ReadAllBytes(path);fi.Refresh();if(bytes.Length!=len||fi.Length!=len||fi.LastWriteTimeUtc!=m)throw new IOException("Un archivo cambió durante la lectura. Cierra el juego.");total+=len;files.Add((Path.GetRelativePath(g.Folder,path).Replace('\\','/'),bytes));}
        var info=new SnapshotInfo(g.Id,Canonical(files),s.Device,s.DeviceId,g.Folder,DateTime.UtcNow,files.Count);
        using var mem=new MemoryStream();using(var z=new ZipArchive(mem,ZipArchiveMode.Create,true)){using(var st=z.CreateEntry("manifest.json").Open())JsonSerializer.Serialize(st,info);foreach(var (name,b) in files){using var st=z.CreateEntry("saves/"+name,CompressionLevel.Optimal).Open();st.Write(b);}}
        if(mem.Length>MaxBytes)throw new IOException("Archivo comprimido supera el límite.");
        return new(mem.ToArray(),info);
    }
    static (SnapshotInfo Info,List<(string Name,byte[] Bytes)> Files) Parse(byte[] bytes,string id)
    {
        if(bytes.LongLength>MaxBytes)throw new IOException("Copia demasiado grande.");
        using var z=new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);var manifests=z.Entries.Where(x=>x.FullName=="manifest.json").ToArray();
        if(manifests.Length!=1||manifests[0].Length>65536)throw new IOException("Manifiesto no válido.");
        SnapshotInfo info;using(var st=manifests[0].Open())info=JsonSerializer.Deserialize<SnapshotInfo>(st)??throw new IOException("Manifiesto vacío.");
        if(info.Game!=id||info.Count<0||info.Count>MaxFiles||z.Entries.Count!=info.Count+1)throw new IOException("La copia no corresponde al juego.");
        long total=0;var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var files=new List<(string Name,byte[] Bytes)>();
        foreach(var e in z.Entries.Where(e=>e.FullName!="manifest.json"))
        {
            if(!e.FullName.StartsWith("saves/"))throw new IOException("Ruta desconocida en ZIP.");
            string n=e.FullName[6..];if(n.Length==0||n.Contains('\\')||n.Split('/').Any(p=>p.Length==0||p=="."||p==".."||p.EndsWith('.')||p.EndsWith(' ')||p.IndexOfAny(Path.GetInvalidFileNameChars())>=0||System.Text.RegularExpressions.Regex.IsMatch(p,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))||!seen.Add(n))throw new IOException("Nombre de archivo peligroso o duplicado.");
            if(e.Length<0||total+e.Length>MaxBytes)throw new IOException("Copia descomprimida demasiado grande.");
            using var st=e.Open();using var mem=new MemoryStream();byte[] buffer=new byte[65536];int read;while((read=st.Read(buffer))>0){if(mem.Length+read>e.Length)throw new IOException("Tamaño ZIP inválido.");mem.Write(buffer,0,read);}if(mem.Length!=e.Length)throw new IOException("Archivo incompleto.");total+=e.Length;files.Add((n,mem.ToArray()));
        }
        if(!Canonical(files).Equals(info.Hash,StringComparison.Ordinal))throw new IOException("La huella de la partida no coincide.");
        return (info,files);
    }
    internal static SaveSnapshot Decode(byte[] bytes,string id)=>new(bytes,Parse(bytes,id).Info);
    internal static string Backup(GameEntry g,SaveSnapshot s)
    {
        string dir=Path.Combine(Store.Root,"Backups",g.Id);string path=Path.Combine(dir,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".zip");LocalFiles.Write(path,s.Bytes);return path;
    }
    internal static void Restore(GameEntry g,Settings s,SaveSnapshot remote,SaveSnapshot expected)
    {
        ValidateFolder(g.Folder);var parsed=Parse(remote.Bytes,g.Id);if(parsed.Files.Count==0)throw new IOException("No se restaura una copia vacía.");
        string folder=Full(g.Folder),parent=Path.GetDirectoryName(folder)!;
        string stage=Path.Combine(parent,".gamesave-stage-"+Guid.NewGuid().ToString("N")),old=Path.Combine(parent,".gamesave-previous-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
        try
        {
            foreach(var (name,b) in parsed.Files){string dest=Path.Combine(stage,name.Replace('/',Path.DirectorySeparatorChar));Directory.CreateDirectory(Path.GetDirectoryName(dest)!);using var f=new FileStream(dest,FileMode.CreateNew);f.Write(b);f.Flush(true);}
            var current=Capture(g,s);if(current.Info.Hash!=expected.Info.Hash)throw new IOException("La partida local cambió durante la descarga. No se toca.");
            Backup(g,current);Directory.Move(folder,old);try{Directory.Move(stage,folder);}catch{Directory.Move(old,folder);throw;}
            // Keep the original directory as a second recovery copy; user can remove it manually.
        }
        finally{if(Directory.Exists(stage)){try{Directory.Delete(stage,true);}catch{}}}
    }
    internal static string RemotePath(GameEntry g)=>"/game-"+g.Id+".zip";
    internal static async Task<SyncState> Inspect(ICloud cloud,GameEntry g,Settings s)
    {
        if(g.Account.Length>0&&g.Account!=s.Account)throw new IOException("Este juego pertenece a otra cuenta de nube. No se cambia automáticamente.");
        var local=await Task.Run(()=>Capture(g,s));var file=await cloud.Read(RemotePath(g));var remote=file==null?null:await Task.Run(()=>Decode(file.Bytes,g.Id));
        string decision;
        if(remote==null)decision=g.Baseline.Length>0?"missing":local.Info.Count>0?"upload":"empty";
        else if(local.Info.Hash==remote.Info.Hash)decision="same";
        else if(g.Baseline.Length==0)decision=local.Info.Count==0?"download":"conflict";
        else if(remote.Info.Hash==g.Baseline)decision=local.Info.Count==0?"conflict":"upload";
        else if(local.Info.Hash==g.Baseline)decision="download";
        else decision="conflict";
        return new(local,remote,file?.Revision,decision);
    }
    internal static async Task<string> Apply(ICloud cloud,GameEntry g,Settings s,SyncState state,string? choice=null)
    {
        string action=choice??state.Decision;
        if(action=="conflict"||action=="missing"||action=="empty")throw new IOException(action=="missing"?"La copia remota desapareció. No se sobrescribe nada automáticamente.":action=="empty"?"No hay partida todavía. Crea una al jugar sin sincronizar.":"Las dos partidas difieren. Elige cuál conservar.");
        if(action=="upload")
        {
            if(state.Local.Info.Count==0)throw new IOException("No se sube una carpeta vacía.");
            if((await Task.Run(()=>Capture(g,s))).Info.Hash!=state.Local.Info.Hash)throw new IOException("La partida cambió durante la confirmación.");
            Backup(g,state.Local);if(state.Remote!=null)Backup(g,state.Remote);
            await cloud.Write(RemotePath(g),state.Local.Bytes,state.Revision);g.Baseline=state.Local.Info.Hash;
        }
        else if(action=="download")
        {
            var remote=state.Remote??throw new IOException("No hay copia remota.");
            var latest=await cloud.Read(RemotePath(g));if(latest?.Revision!=state.Revision)throw new IOException("La copia en Dropbox cambió durante la comprobación. Vuelve a intentarlo.");
            await Task.Run(()=>Restore(g,s,remote,state.Local));g.Baseline=remote.Info.Hash;
        }
        else if(action=="same")g.Baseline=state.Local.Info.Hash;
        else throw new IOException("Operación desconocida.");
        g.Account=s.Account;Store.Save(s);return action=="upload"?"Partida subida":action=="download"?"Partida restaurada":"Partida actualizada";
    }
}
