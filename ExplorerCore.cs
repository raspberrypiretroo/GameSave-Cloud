using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameSaveCloud;

internal sealed record CatalogGame(string Name, string? Alias, int? SteamId, string[] Patterns, string[] InstallDirs, bool Registry)
{
    public override string ToString()=>Name;
}
internal sealed record ExplorerRoute(string Path, string State, string Detail, bool Exists, int Files, DateTime? Last)
{
    public string Summary=>State+" · "+Detail+(Exists?" · "+Files+(Files>=1000?"+":"")+" archivos"+(Last.HasValue?" · Último cambio: "+Last.Value.ToLocalTime().ToString("dd/MM HH:mm"):""):"");
}
internal sealed record FileStamp(long Size, DateTime Modified);
internal sealed record ScanSnapshot(Dictionary<string,FileStamp> Files, bool Limited);
internal static class ExplorerCore
{
    static string? YamlKey(string s)
    {
        int i=s.LastIndexOf(':'); if(i<=0)return null;
        string key=s[..i].Trim(); if(key.Length==0)return null;
        if(key.StartsWith('"')&&key.EndsWith('"'))try{return JsonSerializer.Deserialize<string>(key);}catch{return null;}
        if(key.StartsWith('\'')&&key.EndsWith('\''))return key[1..^1].Replace("''","'");
        return key;
    }
    static string Scalar(string s)=>YamlKey(s+":")??s;
    internal static List<CatalogGame> Parse(string yaml)
    {
        var result=new List<CatalogGame>();
        string? title=null, alias=null, path=null;int? steam=null;
        string section="";bool save=false,config=false,registry=false;
        var patterns=new List<string>();var dirs=new List<string>();
        void FlushPath(){if(path!=null&&(save||!config)&&patterns.Count<300)patterns.Add(path);path=null;save=config=false;}
        void FlushGame(){FlushPath();if(title!=null)result.Add(new(title,alias,steam,patterns.ToArray(),dirs.ToArray(),registry));title=alias=null;steam=null;registry=false;patterns.Clear();dirs.Clear();section="";}
        using var reader=new StringReader(yaml);string? line;
        while((line=reader.ReadLine())!=null)
        {
            if(line.Length>4096||string.IsNullOrWhiteSpace(line)||line.TrimStart().StartsWith('#'))continue;
            int indent=line.Length-line.TrimStart(' ').Length;string s=line.Trim();
            if(indent==0){FlushGame();if(s.EndsWith(':')&&!s.StartsWith("---"))title=YamlKey(s);continue;}
            if(title==null)continue;
            if(indent==2){FlushPath();section=s.TrimEnd(':');if(s.StartsWith("alias: "))alias=Scalar(s[7..]);if(s=="registry:")registry=true;continue;}
            if(indent==4&&section=="steam"&&s.StartsWith("id: ")&&int.TryParse(s[4..],out int id)&&id>0)steam=id;
            if(indent==4&&section=="installDir"&&YamlKey(s) is string d&&dirs.Count<30)dirs.Add(d);
            if(indent==4&&section=="files"){FlushPath();path=YamlKey(s);continue;}
            if(path!=null&&indent>=6){if(s=="- save")save=true;if(s=="- config")config=true;}
        }
        FlushGame();return result;
    }
    internal static CatalogGame Resolve(CatalogGame entry,IReadOnlyDictionary<string,CatalogGame> index)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while(entry.Alias is string a&&seen.Add(entry.Name)&&index.TryGetValue(a,out var next))entry=next;
        return entry;
    }
    internal static string Normal(string text)=>string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    internal static IEnumerable<CatalogGame> Filter(IEnumerable<CatalogGame> entries,string query,int limit=250)
    {
        string normal=Normal(query);
        if(normal.Length==0)return entries.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).Take(limit);
        return entries.Where(x=>Normal(x.Name).Contains(normal)).OrderBy(x=>Normal(x.Name)==normal?0:Normal(x.Name).StartsWith(normal)?1:2).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).Take(limit);
    }
    static bool SafeDir(string p){try{return Directory.Exists(p)&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)==0;}catch{return false;}}
    static bool SafeFile(string p){try{return File.Exists(p)&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)==0;}catch{return false;}}
    static bool LocalAbsolute(string p)=>System.IO.Path.IsPathFullyQualified(p)&&!p.StartsWith(@"\\")&&!p.StartsWith("//");
    static bool Skip(string p)=>Regex.IsMatch(System.IO.Path.GetFileName(p),@"^(cache|caches|logs?|temp|tmp|shadercache|shaders|crashes|crashdumps|webcache|node_modules|\.git)$",RegexOptions.IgnoreCase);
    static string? Folder(string p)=>SafeDir(p)?p:SafeFile(p)?System.IO.Path.GetDirectoryName(p):null;
    internal static bool LikelySave(string p)=>Regex.IsMatch(p,@"(^|[\\/_. -])(save|saves|savegames|savedata|savedgames|slot\d*|profiles)([\\/_. -]|$)|\.(sav|save|savegame|srm|slot|ess|fos|sl2|rpgsave|rvdata2|sgd|gci|dsav)$",RegexOptions.IgnoreCase);
    internal static bool IsSafeFolder(string p)
    {
        if(!LocalAbsolute(p)||!SafeDir(p))return false;
        try{var d=new DirectoryInfo(p);while(d!=null){if((d.Attributes&FileAttributes.ReparsePoint)!=0)return false;d=d.Parent;}return true;}catch{return false;}
    }
    internal static List<ExplorerRoute> Paths(CatalogGame entry,IReadOnlyDictionary<string,string> tokens,string? current)
    {
        var found=new Dictionary<string,ExplorerRoute>(StringComparer.OrdinalIgnoreCase);
        void Add(string p,string state,string detail,bool exists)
        {
            if(found.Count>=250)return;
            if(exists){if(!IsSafeFolder(p))return;try{p=System.IO.Path.GetFullPath(p);}catch{return;}}
            if(found.ContainsKey(p))return;
            int count=0;DateTime? last=null;
            if(exists){try{foreach(var f in Directory.EnumerateFiles(p).Take(1000)){if(!SafeFile(f))continue;count++;var t=File.GetLastWriteTimeUtc(f);if(last==null||t>last)last=t;}}catch{detail+=" · lectura parcial";}}
            found[p]=new(p,state,detail,exists,count,last);
        }
        if(!string.IsNullOrWhiteSpace(current)&&IsSafeFolder(current))Add(current,"Encontrada","Ruta registrada en GameSave Cloud",true);
        foreach(var pattern in entry.Patterns)
        {
            string expanded=pattern;
            foreach(var pair in tokens.Where(x=>!string.IsNullOrWhiteSpace(x.Value)))expanded=expanded.Replace(pair.Key,pair.Value,StringComparison.Ordinal);
            if(expanded.Contains("<storeUserId>"))expanded=expanded.Replace("<storeUserId>","*");
            if(expanded.Contains('<')||expanded.Contains('>')){if(!pattern.StartsWith("<xdg")&&!pattern.StartsWith("<darwin"))Add(pattern,"Por comprobar","Variable de ruta sin resolver",false);continue;}
            if(!LocalAbsolute(expanded)||expanded.Split('/','\\').Any(s=>s==".."||s=="."))continue;
            var roots=tokens.Values.Where(v=>!string.IsNullOrWhiteSpace(v)&&LocalAbsolute(v)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(v=>v.Length);
            string normalized=expanded.Replace('/',System.IO.Path.DirectorySeparatorChar).Replace('\\',System.IO.Path.DirectorySeparatorChar);
            string? root=roots.FirstOrDefault(r=>normalized.StartsWith(r.TrimEnd('/','\\')+System.IO.Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
            if(root==null)continue;
            var parts=normalized[(root.TrimEnd('/','\\').Length+1)..].Split(System.IO.Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length==0||parts.Length>30||!IsSafeFolder(root)){Add(normalized,"Por comprobar","No se puede comprobar la raíz",false);continue;}
            var nodes=new List<string>{root};
            bool limited=false;
            foreach(var part in parts)
            {
                var next=new List<string>();
                foreach(var parent in nodes.Where(SafeDir))
                {
                    if(part=="**"){limited=true;break;}
                    try{
                        if(part.Contains('*')||part.Contains('?')){foreach(var item in Directory.EnumerateFileSystemEntries(parent,part).Take(101)){if(next.Count>=100){limited=true;break;}if(SafeDir(item)||SafeFile(item))next.Add(item);}}
                        else {var item=System.IO.Path.Combine(parent,part);if(SafeDir(item)||SafeFile(item))next.Add(item);}
                    }catch{limited=true;}
                    if(limited)break;
                }
                nodes=next;if(limited||nodes.Count==0)break;
            }
            if(limited){Add(normalized,"Por comprobar","Patrón amplio o acceso limitado",false);continue;}
            if(nodes.Count==0){Add(normalized,"No encontrada","Ruta conocida por Ludusavi",false);continue;}
            foreach(var node in nodes){var folder=Folder(node);if(folder!=null&&!folder.Equals(root,StringComparison.OrdinalIgnoreCase))Add(folder,"Encontrada","Ludusavi · verifica el contenido",true);}
        }
        return found.Values.OrderByDescending(x=>x.Exists).ThenByDescending(x=>x.Last).ToList();
    }
    internal static ScanSnapshot Snapshot(IEnumerable<string> roots,int maxFiles=30000,int maxSeconds=12)
    {
        var files=new Dictionary<string,FileStamp>(StringComparer.OrdinalIgnoreCase);
        var queue=new Queue<(string Path,int Depth)>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in roots.Where(IsSafeFolder).Distinct(StringComparer.OrdinalIgnoreCase))queue.Enqueue((p,0));
        var clock=Stopwatch.StartNew();int count=0;bool limited=false;
        while(queue.Count>0)
        {
            if(count>=maxFiles||clock.Elapsed.TotalSeconds>=maxSeconds){limited=true;break;}
            var (dir,depth)=queue.Dequeue();if(!seen.Add(dir)||!SafeDir(dir)||Skip(dir))continue;
            try{
                foreach(var item in Directory.EnumerateFileSystemEntries(dir))
                {
                    if(++count>maxFiles||clock.Elapsed.TotalSeconds>=maxSeconds){limited=true;break;}
                    if(Skip(item))continue;
                    if(SafeDir(item)){if(depth<7)queue.Enqueue((item,depth+1));else limited=true;}
                    else if(SafeFile(item)&&LikelySave(item)){var f=new FileInfo(item);files[item]=new(f.Length,f.LastWriteTimeUtc);}
                }
            }catch{limited=true;}
        }
        return new(files,limited);
    }
    internal static List<ExplorerRoute> Changes(ScanSnapshot before,ScanSnapshot after)=>after.Files.Where(x=>!before.Files.TryGetValue(x.Key,out var old)||old!=x.Value).GroupBy(x=>System.IO.Path.GetDirectoryName(x.Key)!,StringComparer.OrdinalIgnoreCase).Select(g=>new ExplorerRoute(g.Key,"Por comprobar","Cambios durante la sesión",true,g.Count(),g.Max(x=>x.Value.Modified))).OrderByDescending(x=>x.Last).Take(100).ToList();
}

