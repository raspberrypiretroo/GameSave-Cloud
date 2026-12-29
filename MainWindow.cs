using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.ComponentModel;
namespace GameSaveCloud;

internal sealed class MainWindow:Window
{
    readonly Settings cfg=Store.Load();
    Dropbox cloud;
    readonly Grid root=new();
    readonly StackPanel nav=new(){Orientation=Orientation.Horizontal};
    readonly ContentControl body=new();
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    readonly Dictionary<string,string> indicators=new(); readonly Dictionary<string,string> details=new();
    List<CatalogGame> catalog=new();
    CatalogGame? selected;
    GameEntry? editing;
    bool busy;
    int epoch;
    string view="Inicio"; string? focusedId;
    string oauthVerifier="",oauthKey="";
    Brush Bg=>Brush(cfg.Dark?"#0C1320":"#EDF2F7"); Brush Panel=>Brush(cfg.Dark?"#192638":"#FFFFFF"); Brush Fore=>Brush(cfg.Dark?"#F2F6FC":"#182334"); Brush Muted=>Brush(cfg.Dark?"#A9B9CD":"#52637A"); Brush Accent=>Brush(cfg.Dark?"#087E87":"#087581");
    static Brush Brush(string c)=>(Brush)new BrushConverter().ConvertFromString(c)!;
    public MainWindow()
    {
        cloud=new(cfg);Title="GameSave Cloud · "+LauncherUpdates.Current.ToString(3);Width=1240;Height=830;MinWidth=860;MinHeight=590;WindowStartupLocation=WindowStartupLocation.CenterScreen;Content=root;FontFamily=new FontFamily("Segoe UI");
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.Children.Add(nav);Grid.SetRow(body,1);root.Children.Add(body);Grid.SetRow(status,2);root.Children.Add(status);status.Padding=new Thickness(22,12,22,12);
        Closing+=(_,e)=>{if(busy){e.Cancel=true;MessageBox.Show("Hay una operación o juego en curso. Espera a que termine.");}};
        ApplyTheme();LoadCatalog();Navigate("Inicio");Say(cfg.ProtectedToken.Length==0?"Conecta Dropbox en Ajustes para empezar.":"Dropbox configurado · pulsa Comprobar para consultar la nube.");
        Loaded+=(_,_)=>{if(cfg.ProtectedToken.Length>0&&cfg.Games.Count>0)_=Run(CheckAll);};
    }
    void ApplyTheme(){root.Background=Bg;Foreground=Fore;status.Foreground=Fore;status.Background=Panel;if(cfg.FullScreen){WindowStyle=WindowStyle.None;WindowState=WindowState.Maximized;}else{WindowStyle=WindowStyle.SingleBorderWindow;WindowState=WindowState.Normal;}}
    TextBlock T(string s,double font=15,bool bold=false,Brush? color=null)=>new(){Text=s,FontSize=font,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,Foreground=color??Fore,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,5)};
    Button B(string s,Action click,bool primary=false){var b=new Button{Content=s,Padding=new Thickness(14,9,14,9),Margin=new Thickness(0,3,8,3),FontSize=14,FontWeight=FontWeights.SemiBold,Background=primary?Accent:Panel,Foreground=primary?Brushes.White:Fore,BorderBrush=Brush(cfg.Dark?"#40516A":"#CCD5E0"),Cursor=Cursors.Hand};b.Click+=(_,_)=>click();return b;}
    Button A(string s,Func<Task> click,bool primary=false)=>B(s,()=>_=Run(click),primary);
    TextBox Input(string text="")=>new(){Text=text,Padding=new Thickness(8),Margin=new Thickness(0,4,0,8),Background=Panel,Foreground=Fore,BorderBrush=Brush(cfg.Dark?"#40516A":"#BCC9D8"),CaretBrush=Fore};
    StackPanel Column()=>new(){Margin=new Thickness(22,15,22,15)};
    StackPanel Row()=>new(){Orientation=Orientation.Horizontal};
    Border Box(UIElement child)=>new(){Background=Panel,CornerRadius=new CornerRadius(10),Padding=new Thickness(16),Margin=new Thickness(0,4,0,10),Child=child};
    ScrollViewer Scroll(UIElement e)=>new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=e};
    void Say(string s){status.Text=(cfg.ProtectedToken.Length>0?"Dropbox configurado":"Dropbox sin conectar")+"   •   "+cfg.Device+"   |   "+s;}
    async Task Run(Func<Task> f)
    {
        if(busy){Say("Hay una operación en curso.");return;}busy=true;nav.IsEnabled=false;body.IsEnabled=false;
        try{await f();}catch(Exception ex){Say("⚠ "+ex.Message);MessageBox.Show(ex.Message,"GameSave Cloud",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{busy=false;nav.IsEnabled=true;body.IsEnabled=true;}
    }
    void Navigate(string tab)
    {
        if(busy)return;view=tab;epoch++;nav.Children.Clear();nav.Margin=new Thickness(22,15,22,5);nav.Children.Add(new TextBlock{Text="GameSave Cloud",Foreground=Fore,FontSize=23,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,32,0)});
        foreach(var n in new[]{"Inicio","Partidas","Ajustes"})nav.Children.Add(B(n,()=>Navigate(n),n==tab));
        body.Content=tab=="Inicio"?Home():tab=="Partidas"?Library():Options();
    }
    void RefreshHome(){if(view=="Inicio")body.Content=Home();}
    async Task CheckAll(){foreach(var g in cfg.Games){try{var s=await SaveEngine.Inspect(cloud,g,cfg);indicators[g.Id]=Decision(s);Remember(g,s);}catch{indicators[g.Id]="Error";details.Remove(g.Id);}}RefreshHome();Say("Comprobación de partidas terminada.");}
    UIElement Home()
    {
        var page=Column();var top=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        top.Children.Add(new TextBlock{Text="Biblioteca",FontSize=28,FontWeight=FontWeights.Bold,Foreground=Fore,Margin=new Thickness(0,3,24,10)});
        top.Children.Add(B("+ Añadir juego",()=>{editing=null;selected=null;Navigate("Partidas");},true));
        top.Children.Add(A("↻ Comprobar estados",CheckAll));page.Children.Add(top);
        if(cfg.Games.Count==0){var empty=new StackPanel();empty.Children.Add(T("Tu biblioteca está vacía",23,true));empty.Children.Add(T("Añade un juego en Partidas, verifica su carpeta de guardado y conecta Dropbox en Ajustes.",15,false,Muted));empty.Children.Add(B("Configurar un juego",()=>Navigate("Partidas"),true));page.Children.Add(Box(empty));return Scroll(page);}
        var hero=new Grid{Height=268,ClipToBounds=true,Background=Brush("#14293B")};var heroArt=new Image{Stretch=Stretch.UniformToFill,HorizontalAlignment=HorizontalAlignment.Stretch,Opacity=.85};
        hero.Children.Add(heroArt);hero.Children.Add(new Border{Background=new LinearGradientBrush(new GradientStopCollection{new(Color.FromArgb(245,10,19,32),0),new(Color.FromArgb(215,10,19,32),.39),new(Color.FromArgb(25,10,19,32),1)},0)});
        var info=new StackPanel{Margin=new Thickness(26,22,26,22),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left,MaxWidth=550};
        var gameTitle=T("",32,true,Brushes.White);var stateText=T("",16,true,Brushes.White);var remoteText=T("",14,false,Brush("#C5D8E9"));info.Children.Add(gameTitle);info.Children.Add(stateText);info.Children.Add(remoteText);
        var actions=new WrapPanel();info.Children.Add(actions);hero.Children.Add(info);
        page.Children.Add(new Border{CornerRadius=new CornerRadius(14),ClipToBounds=true,Child=hero,Margin=new Thickness(0,5,0,18)});
        void Focus(GameEntry g)
        {
            focusedId=g.Id;gameTitle.Text=g.Name;stateText.Text="● "+indicators.GetValueOrDefault(g.Id,"Sin comprobar");remoteText.Text=details.GetValueOrDefault(g.Id,"");
            heroArt.Source=Artwork.Cached(g.Id,ArtKind.Hero)??Artwork.Cached(g.Id,ArtKind.Landscape)??ExplorerArtwork.Cached(Catalog(g))??Artwork.Cached(g.Id,ArtKind.Portrait);
            actions.Children.Clear();actions.Children.Add(A("▶  Jugar",()=>GameOperation(g,()=>Play(g)),true));actions.Children.Add(B("▧  Cambiar carátula",()=>ChooseArtwork(g)));actions.Children.Add(B("Editar partida",()=>EditGame(g)));actions.Children.Add(A("↻ Sincronizar",()=>GameOperation(g,()=>Sync(g))));
        }
        Focus(cfg.Games.FirstOrDefault(g=>g.Id==focusedId)??cfg.Games[0]);
        page.Children.Add(T("Tus juegos · "+cfg.Games.Count,20,true));
        var wrap=new WrapPanel();
        foreach(var g in cfg.Games)
        {
            var card=new StackPanel{Width=188,Margin=new Thickness(0,4,16,16)};
            var image=new Image{Height=246,Stretch=Stretch.UniformToFill,Source=Artwork.Cached(g.Id,ArtKind.Portrait)??Artwork.Cached(g.Id,ArtKind.Hero)??ExplorerArtwork.Cached(Catalog(g))};
            var overlay=new Grid{Height=246,Background=Brush("#263B50"),ClipToBounds=true};overlay.Children.Add(image);
            if(image.Source==null){var title=T(g.Name,22,true,Brushes.White);title.Margin=new Thickness(15);title.VerticalAlignment=VerticalAlignment.Center;overlay.Children.Add(title);}
            var state=indicators.GetValueOrDefault(g.Id,"Sin comprobar");
            var (mark,color)=state switch{"Actualizada"=>("✓","#158558"),"Descarga pendiente"=>("↓","#A76A08"),"Subida pendiente"=>("↑","#A76A08"),"Sincronizando"=>("↻","#167CAF"),"Conflicto" or "Error"=>("!","#B83D51"),_=>("·","#43566C")};
            var badge=new Border{Background=Brush(color),CornerRadius=new CornerRadius(8),Padding=new Thickness(9,4,9,2),Margin=new Thickness(8),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Child=T(mark,17,true,Brushes.White),ToolTip=state};overlay.Children.Add(badge);
            var border=new Border{CornerRadius=new CornerRadius(12),BorderBrush=Brush("#30445A"),BorderThickness=new Thickness(2),Child=overlay,Cursor=Cursors.Hand};
            border.MouseEnter+=(_,_)=>{border.BorderBrush=Accent;Focus(g);};border.MouseLeave+=(_,_)=>border.BorderBrush=Brush("#30445A");border.MouseLeftButtonUp+=(_,e)=>{if(e.Handled)return;_=Run(()=>GameOperation(g,()=>Play(g)));};
            var menu=new ContextMenu();void Item(string label,Action action){var m=new MenuItem{Header=label};m.Click+=(_,_)=>action();menu.Items.Add(m);}
            Item("Cambiar carátula",()=>ChooseArtwork(g));Item("Editar partida",()=>EditGame(g));Item("Sincronizar",()=>_=Run(()=>GameOperation(g,()=>Sync(g))));border.ContextMenu=menu;
            card.Children.Add(border);card.Children.Add(T(g.Name,15,true));card.Children.Add(T(state,12,false,Muted));var coverButton=B("▧ Carátula",()=>ChooseArtwork(g));coverButton.HorizontalAlignment=HorizontalAlignment.Right;coverButton.VerticalAlignment=VerticalAlignment.Bottom;coverButton.Margin=new Thickness(5);overlay.Children.Add(coverButton);wrap.Children.Add(card);
        }
        page.Children.Add(wrap);return Scroll(page);
    }
    void EditGame(GameEntry g){editing=g;selected=Catalog(g);Navigate("Partidas");}
    void ChooseArtwork(GameEntry g,Image? preview=null)
    {
        var picker=new ArtworkPicker(this,g,cfg);picker.ShowDialog();
        if(preview!=null)preview.Source=Artwork.Cached(g.Id,ArtKind.Hero)??Artwork.Cached(g.Id,ArtKind.Portrait)??preview.Source;
        RefreshHome();
        if(picker.Changed)Say("Imágenes guardadas · "+g.Name);
    }
    void Remember(GameEntry g,SyncState s){if(s.Remote!=null)details[g.Id]="Última copia: "+s.Remote.Info.Utc.ToLocalTime().ToString("dd/MM/yyyy HH:mm")+" · "+s.Remote.Info.Device;else details.Remove(g.Id);}
    async Task GameOperation(GameEntry g,Func<Task> operation){try{await operation();}catch{indicators[g.Id]="Error";RefreshHome();throw;}finally{RefreshHome();}}
    static string Decision(SyncState s)=>s.Decision switch{"same"=>"Actualizada","upload"=>"Subida pendiente","download"=>"Descarga pendiente","conflict"=>"Conflicto","empty"=>"Sin partida","missing"=>"Copia remota ausente",_=>"Sin comprobar"};
    CatalogGame Catalog(GameEntry g)=>catalog.FirstOrDefault(x=>x.Name==g.Name)??new(g.Name,null,g.SteamId,[],[],false);
    async Task<bool> Synchronize(GameEntry g,bool beforePlay=false)
    {
        if(cfg.ProtectedToken.Length==0)throw new IOException("Conecta Dropbox en Ajustes antes de sincronizar.");
        var running=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(g.Exe));try{if(running.Length>0)throw new IOException("El ejecutable del juego sigue abierto. Ciérralo antes de sincronizar.");}finally{foreach(var p in running)p.Dispose();}
        await cloud.Check();Say("Comprobando "+g.Name+"…");var s=await SaveEngine.Inspect(cloud,g,cfg);indicators[g.Id]=Decision(s);string? choice=null;
        if(s.Decision=="empty"&&beforePlay){Say("Primera sesión: todavía no hay partida guardada.");return true;}
        if(s.Decision=="conflict"){RefreshHome();string remote=s.Remote==null?"sin copia":s.Remote.Info.Device+" · "+s.Remote.Info.Utc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");var decision=MessageBox.Show("Las partidas son diferentes. Se conservará una copia local de ambas antes de subir o restaurar.\n\nNube: "+remote+"\n\nSí: conservar la partida LOCAL.\nNo: recuperar la partida de DROPBOX.\nCancelar: no modificar nada.","Conflicto de partidas",MessageBoxButton.YesNoCancel,MessageBoxImage.Warning);if(decision==MessageBoxResult.Cancel){Say("Conflicto pendiente. No se modificó ninguna partida.");return false;}choice=decision==MessageBoxResult.Yes?"upload":"download";if(s.Remote!=null)SaveEngine.Backup(g,s.Remote);}
        indicators[g.Id]="Sincronizando";RefreshHome();string result=await SaveEngine.Apply(cloud,g,cfg,s,choice);indicators[g.Id]="Actualizada";if((choice??s.Decision)=="upload")details[g.Id]="Última copia: "+s.Local.Info.Utc.ToLocalTime().ToString("dd/MM/yyyy HH:mm")+" · "+s.Local.Info.Device;Say(result+" · "+g.Name);
        try{await cloud.Register(g);}catch{Say(result+" · No se pudo publicar el registro de este dispositivo.");}
        return true;
    }
    async Task Sync(GameEntry g){await Synchronize(g);RefreshHome();}
    async Task Play(GameEntry g)
    {
        if(!File.Exists(g.Exe)||!g.Exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new IOException("No se encuentra el ejecutable. Modifícalo en Partidas.");
        if(!await Synchronize(g,true)){RefreshHome();return;}
        var started=DateTime.UtcNow;using var proc=Process.Start(new ProcessStartInfo(g.Exe,g.Args){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(g.Exe)!})??throw new IOException("No se pudo iniciar el juego.");Say("Jugando a "+g.Name+" · esperando al cierre del ejecutable.");
        RefreshHome();await proc.WaitForExitAsync();
        if(g.IsLauncher||proc.ExitCode!=0||DateTime.UtcNow-started<TimeSpan.FromSeconds(10)){
            if(MessageBox.Show("El ejecutable es un lanzador, terminó rápidamente o devolvió un error. ¿Ha terminado por completo el juego? Confirma solo cuando no quede ninguna ventana ni proceso del juego abierto.","Fin de sesión",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes){Say("Sincronización aplazada. Usa Sincronizar cuando termine el juego.");return;}}
        await Synchronize(g);RefreshHome();
    }
    void LoadCatalog(){if(SaveDatabase.Installed)catalog=ExplorerCore.Parse(File.ReadAllText(SaveDatabase.FilePath));}
    UIElement Library()
    {
        var grid=new Grid();grid.ColumnDefinitions.Add(new(){Width=new GridLength(310)});grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var left=Column();left.Children.Add(T("Buscar un juego",22,true));var query=Input();left.Children.Add(query);var list=new ListBox{Height=280,Background=Panel,Foreground=Fore,BorderBrush=Muted};left.Children.Add(list);
        var detail=Column();Grid.SetColumn(detail,1);var detailScroll=Scroll(detail);Grid.SetColumn(detailScroll,1);grid.Children.Add(detailScroll);
        void Filter(){list.ItemsSource=ExplorerCore.Filter(catalog,query.Text,150).ToList();}
        query.TextChanged+=(_,_)=>Filter();Filter();
        list.SelectionChanged+=(_,_)=>{if(list.SelectedItem is CatalogGame game){selected=ExplorerCore.Resolve(game,catalog.GroupBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToDictionary(x=>x.Key,x=>x.First(),StringComparer.OrdinalIgnoreCase));editing=cfg.Games.FirstOrDefault(g=>g.Id==Store.GameId(selected.Name));Detail(detail,selected,editing);}};
        left.Children.Add(A("Descargar / actualizar Ludusavi",async()=>{Say("Descargando base de datos…");await SaveDatabase.Update();LoadCatalog();Filter();Say("Base actualizada · "+catalog.Count+" juegos.");},true));
        left.Children.Add(A("Comprobar base de datos",async()=>Say(await SaveDatabase.Status())));
        left.Children.Add(B("Añadir juego manualmente",()=>{selected=null;editing=null;Detail(detail,null,null);}));
        left.Children.Add(T("Juegos registrados",18,true));var registered=new ListBox{Height=190,Background=Panel,Foreground=Fore,ItemsSource=cfg.Games,DisplayMemberPath="Name"};left.Children.Add(registered);
        registered.SelectionChanged+=(_,_)=>{if(registered.SelectedItem is GameEntry g){editing=g;selected=Catalog(g);Detail(detail,selected,g);}};
        var leftScroll=Scroll(left);grid.Children.Add(leftScroll);
        if(editing!=null)Detail(detail,Catalog(editing),editing);else Detail(detail,selected,null);
        return grid;
    }
    void Detail(StackPanel panel,CatalogGame? cat,GameEntry? current)
    {
        int token=++epoch;panel.Children.Clear();panel.Children.Add(T(current==null?"Preparar juego":"Editar juego",25,true));
        var hero=new Image{Height=185,Stretch=Stretch.Uniform,Source=(current==null?null:Artwork.Cached(current.Id,ArtKind.Hero)??Artwork.Cached(current.Id,ArtKind.Portrait))??(cat==null?null:ExplorerArtwork.Manual(cat)??ExplorerArtwork.Cached(cat))};panel.Children.Add(new Border{Background=Panel,CornerRadius=new CornerRadius(8),Child=hero});
        var description=T(cat==null?"Selecciona un título de Ludusavi o escribe el nombre manualmente.":ExplorerArtwork.CachedDescription(cat)??"Buscando información del juego…",14,false,Muted);panel.Children.Add(description);
        if(current!=null)panel.Children.Add(B("▧ Cambiar carátula / fondo · SteamGridDB",()=>ChooseArtwork(current,hero),true));else panel.Children.Add(T("Guarda el juego para elegir su carátula en SteamGridDB.",14,false,Muted)); if(cat!=null)_=LoadArtwork(cat,hero,description,token);
        panel.Children.Add(T("Nombre del juego",14,true));var name=Input(current?.Name??cat?.Name??"");name.IsReadOnly=current!=null;panel.Children.Add(name);
        panel.Children.Add(T("Ejecutable (.exe)",14,true));var exe=Input(current?.Exe??"");panel.Children.Add(exe);
        panel.Children.Add(B("Elegir ejecutable",()=>{var d=new Microsoft.Win32.OpenFileDialog{Filter="Ejecutable (*.exe)|*.exe",CheckFileExists=true};if(d.ShowDialog()==true)exe.Text=d.FileName;}));
        panel.Children.Add(T("Argumentos opcionales",14,true));var args=Input(current?.Args??"");panel.Children.Add(args);
        var launcher=new CheckBox{Content="Es un lanzador que abre otro proceso (confirmar cierre real del juego)",IsChecked=current?.IsLauncher??false,Foreground=Fore,Margin=new Thickness(0,4,0,8)};panel.Children.Add(launcher);
        panel.Children.Add(T("Carpeta de guardado (solo partidas)",14,true));var folder=Input(current?.Folder??"");panel.Children.Add(folder);
        var bar=new WrapPanel();bar.Children.Add(B("Buscar rutas conocidas",()=>_=Run(async()=>{if(cat==null)throw new IOException("Selecciona el juego en Ludusavi o elige una carpeta manualmente.");var paths=await Task.Run(()=>ExplorerCore.Paths(cat,Tokens(exe.Text),null));routes.ItemsSource=paths;Say(paths.Count+" posibles rutas · selecciona una y verifica su contenido.");}),true));bar.Children.Add(B("Elegir carpeta",()=>{using var f=new System.Windows.Forms.FolderBrowserDialog{Description="Selecciona exclusivamente la carpeta de partidas"};if(f.ShowDialog()==System.Windows.Forms.DialogResult.OK)folder.Text=f.SelectedPath;}));bar.Children.Add(B("Abrir carpeta",()=>{try{SaveEngine.ValidateFolder(folder.Text);Process.Start(new ProcessStartInfo(folder.Text){UseShellExecute=true});}catch(Exception ex){Say(ex.Message);}}));bar.Children.Add(B("Copiar ruta",()=>{if(!string.IsNullOrWhiteSpace(folder.Text)){Clipboard.SetText(folder.Text);Say("Ruta copiada.");}}));panel.Children.Add(bar);
        var routeList=new ListBox{Height=110,Background=Panel,Foreground=Fore,DisplayMemberPath="Path"};panel.Children.Add(routeList);routes=routeList;
        routeList.SelectionChanged+=(_,_)=>{if(routeList.SelectedItem is ExplorerRoute r){Say(r.Summary);if(r.Exists)folder.Text=r.Path;}};
        panel.Children.Add(T("La ruta se guardará únicamente para "+cfg.Device+". Verifica que no contiene el juego completo, datos personales ni archivos de configuración gráfica.",13,false,Muted));
        var devices=T("Dispositivos: "+cfg.Device+" · "+(current?.Folder??"por configurar"),14);panel.Children.Add(devices);
        if(current!=null){panel.Children.Add(A("Consultar dispositivos de Dropbox",async()=>{await cloud.Check();var rows=await cloud.Devices(current);devices.Text=rows.Count==0?"No hay otros registros todavía.":string.Join("\n",rows.Select(d=>d.Name+" · "+d.Platform+"\n"+d.Folder+" · "+d.Utc.ToLocalTime().ToString("dd/MM HH:mm")));}));}
        var buttons=new WrapPanel();buttons.Children.Add(A("Guardar juego",async()=>{string n=name.Text.Trim();if(n.Length==0||n.Length>150)throw new IOException("Introduce un nombre válido.");if(!File.Exists(exe.Text)||!exe.Text.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new IOException("Selecciona el ejecutable correcto.");SaveEngine.ValidateFolder(folder.Text);string ep=Path.GetFullPath(exe.Text),fp=Path.GetFullPath(folder.Text);if(ep.StartsWith(fp.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("La carpeta de guardado contiene el ejecutable. Selecciona solo las partidas.");string id=current?.Id??Store.GameId(n);if(current==null&&cfg.Games.Any(g=>g.Id==id))throw new IOException("El juego ya está registrado.");if(MessageBox.Show("¿Confirmas que esta carpeta contiene únicamente los datos que quieres sincronizar?\n"+fp,"Confirmar ruta",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;var g=current??new GameEntry{Name=n,Id=id,SteamId=cat?.SteamId};if(g.Folder!=fp){g.Baseline="";g.Account="";}g.Exe=ep;g.Args=args.Text;g.IsLauncher=launcher.IsChecked==true;g.Folder=fp;if(current==null)cfg.Games.Add(g);Store.Save(cfg);editing=g;indicators.Remove(g.Id);Say("Juego guardado · "+g.Name);if(cfg.ProtectedToken.Length>0){try{await cloud.Check();await cloud.Register(g);}catch(Exception ex){Say("Juego guardado localmente; registro remoto pendiente: "+ex.Message);}}if(cat!=null&&Artwork.Cached(g.Id,ArtKind.Hero)==null&&ExplorerArtwork.Cached(cat) is BitmapSource bmp){try{var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));using var m=new MemoryStream();enc.Save(m);Artwork.Save(g.Id,ArtKind.Hero,m.ToArray());}catch{}}body.Content=Library();},true));
        if(current!=null){buttons.Children.Add(A("Sincronizar ahora",()=>GameOperation(current,()=>Sync(current))));buttons.Children.Add(B("Copias locales",()=>{var path=Path.Combine(Store.Root,"Backups",current.Id);Directory.CreateDirectory(path);Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}));buttons.Children.Add(B("Importar carátula",()=>{var d=new Microsoft.Win32.OpenFileDialog{Filter="Imágenes|*.png;*.jpg;*.jpeg;*.webp"};if(d.ShowDialog()==true){try{Artwork.Import(current.Id,ArtKind.Portrait,d.FileName);Say("Carátula guardada.");}catch(Exception ex){Say(ex.Message);}}}));}
        panel.Children.Add(buttons);
    }
    ListBox routes=null!;
    static Dictionary<string,string> Tokens(string exe){string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);var t=new Dictionary<string,string>{["<home>"]=home,["<osUserName>"]=Environment.UserName,["<winAppData>"]=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),["<winLocalAppData>"]=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),["<winLocalAppDataLow>"]=Path.Combine(home,"AppData","LocalLow"),["<winDocuments>"]=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),["<winSavedGames>"]=Path.Combine(home,"Saved Games"),["<winProgramData>"]=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)};if(File.Exists(exe))t["<base>"]=Path.GetDirectoryName(exe)!;return t;}
    async Task LoadArtwork(CatalogGame cat,Image image,TextBlock description,int token)
    {
        bool Active()=>epoch==token&&view=="Partidas";
        try{if(image.Source==null){var art=await ExplorerArtwork.GridDb(cat,cfg.ArtworkKey,Active);if(Active()&&art!=null)image.Source=art;}}catch{}
        try{if(!Active())return;var (desc,header)=await ExplorerArtwork.Steam(cat,Active);if(!Active())return;if(desc!=null){description.Text=desc;ExplorerArtwork.SaveDescription(cat,desc);}else if(ExplorerArtwork.CachedDescription(cat)==null)description.Text="No hay descripción disponible.";if(image.Source==null&&header!=null){var b=await ExplorerArtwork.SteamImage(header);if(Active()){Artwork.Save(ExplorerArtwork.Id(cat),ArtKind.Hero,b);image.Source=ExplorerArtwork.Cached(cat);}}}catch{if(Active()&&ExplorerArtwork.CachedDescription(cat)==null)description.Text="Ficha en línea no disponible. Puedes configurar el juego igualmente.";}
    }
    UIElement Options()
    {
        var page=Column();page.Children.Add(T("Ajustes",27,true));var storage=new StackPanel();storage.Children.Add(T("Dropbox",20,true));storage.Children.Add(T(cfg.ProtectedToken.Length==0?"No conectado":"Cuenta: "+cfg.AccountName,16,false,Muted));
        storage.Children.Add(T("App key de Dropbox (no el secreto de aplicación)",14,true));var appkey=Input(cfg.AppKey);storage.Children.Add(appkey);
        storage.Children.Add(B("Consola de desarrolladores de Dropbox",()=>Process.Start(new ProcessStartInfo("https://www.dropbox.com/developers/apps"){UseShellExecute=true})));
        storage.Children.Add(T("Crea una aplicación Scoped access → App folder. Activa account_info.read, files.metadata.read, files.content.read y files.content.write; guarda los permisos. Copia la App key de Settings.",14,false,Muted));
        storage.Children.Add(B("1. Autorizar en el navegador",()=>{try{var a=Dropbox.Authorize(appkey.Text.Trim());oauthVerifier=a.Verifier;oauthKey=appkey.Text.Trim();Process.Start(new ProcessStartInfo(a.Url){UseShellExecute=true});Say("Autoriza Dropbox y copia el código que se muestra.");}catch(Exception ex){Say(ex.Message);}},true));
        var code=Input();storage.Children.Add(T("Código de autorización (solo una vez)",14));storage.Children.Add(code);
        var line=new WrapPanel();line.Children.Add(A("2. Conectar Dropbox",async()=>{if(oauthVerifier.Length==0||oauthKey!=appkey.Text.Trim())throw new IOException("Primero inicia la autorización.");var c=new Dropbox(cfg);await c.Connect(oauthKey,code.Text,oauthVerifier);cloud=c;oauthVerifier=oauthKey="";code.Clear();Say("Dropbox conectado: "+cfg.AccountName);body.Content=Options();},true));line.Children.Add(A("Probar conexión",async()=>{await cloud.Check();Say("Dropbox conectado correctamente · "+cfg.AccountName);}));line.Children.Add(B("Desconectar localmente",()=>{cfg.ProtectedToken="";cfg.Account="";cfg.AccountName="";Store.Save(cfg);cloud=new(cfg);body.Content=Options();Say("Cuenta desconectada localmente.");}));storage.Children.Add(line);var storageDetails=new Expander{Header=cfg.ProtectedToken.Length==0?"Configurar Dropbox":"Dropbox · "+cfg.AccountName,IsExpanded=cfg.ProtectedToken.Length==0,Foreground=Fore,Content=Box(storage),Margin=new Thickness(0,8,0,8)};
        var general=new StackPanel();general.Children.Add(T("Dispositivo y apariencia",20,true));general.Children.Add(T("Nombre del dispositivo",14,true));var device=Input(cfg.Device);general.Children.Add(device);general.Children.Add(T("Clave API SteamGridDB",14,true));var art=new PasswordBox{Password=cfg.ArtworkKey,Padding=new Thickness(8),Margin=new Thickness(0,4,0,8),Background=Panel,Foreground=Fore};general.Children.Add(art);var showKey=new CheckBox{Content="Mostrar clave",Foreground=Fore};var visibleKey=Input(cfg.ArtworkKey);visibleKey.Visibility=Visibility.Collapsed;showKey.Checked+=(_,_)=>{visibleKey.Text=art.Password;art.Visibility=Visibility.Collapsed;visibleKey.Visibility=Visibility.Visible;};showKey.Unchecked+=(_,_)=>{art.Password=visibleKey.Text;visibleKey.Visibility=Visibility.Collapsed;art.Visibility=Visibility.Visible;};general.Children.Add(visibleKey);general.Children.Add(showKey);string CurrentKey()=>showKey.IsChecked==true?visibleKey.Text.Trim():art.Password.Trim();var artActions=new WrapPanel();artActions.Children.Add(B("Obtener mi clave API",()=>Process.Start(new ProcessStartInfo("https://www.steamgriddb.com/profile/preferences/api"){UseShellExecute=true})));artActions.Children.Add(A("Comprobar y guardar clave",async()=>{var k=CurrentKey();await Artwork.Search(k,"Portal");cfg.ArtworkKey=k;Store.Save(cfg);Say("SteamGridDB conectado. Clave guardada localmente.");},true));general.Children.Add(artActions);var dark=new CheckBox{Content="Modo oscuro",IsChecked=cfg.Dark,Foreground=Fore,Margin=new Thickness(0,8,0,8)};var full=new CheckBox{Content="Pantalla completa",IsChecked=cfg.FullScreen,Foreground=Fore,Margin=new Thickness(0,8,0,8)};general.Children.Add(dark);general.Children.Add(full);general.Children.Add(B("Guardar ajustes",()=>{cfg.Device=device.Text.Trim().Length==0?Environment.MachineName:device.Text.Trim();cfg.ArtworkKey=CurrentKey();cfg.Dark=dark.IsChecked==true;cfg.FullScreen=full.IsChecked==true;Store.Save(cfg);ApplyTheme();Navigate("Ajustes");Say("Configuración guardada.");},true));page.Children.Add(Box(general));page.Children.Add(storageDetails);
        var sync=new StackPanel();sync.Children.Add(T("Protección de partidas",20,true));sync.Children.Add(T("Comprobación antes y después de jugar · copias locales automáticas · bloqueo de conflictos · nunca se suben carpetas vacías.",15));sync.Children.Add(B("Abrir copias de seguridad",()=>{var p=Path.Combine(Store.Root,"Backups");Directory.CreateDirectory(p);Process.Start(new ProcessStartInfo(p){UseShellExecute=true});}));page.Children.Add(Box(sync));
        var update=new StackPanel();update.Children.Add(T("Actualizaciones",20,true));update.Children.Add(T("Versión instalada: "+LauncherUpdates.Current.ToString(3)));update.Children.Add(A("Buscar actualizaciones",async()=>{Say("Buscando actualizaciones…");var r=await LauncherUpdates.Check();if(r==null){Say("Programa actualizado.");return;}if(MessageBox.Show("Disponible "+r.Tag+". ¿Descargar e instalar?","Actualización",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;await LauncherUpdates.Prepare(r);busy=false;Application.Current.Shutdown();},true));page.Children.Add(Box(update));return Scroll(page);
    }
    internal static void UiCheck(string directory)
    {
        if(Environment.GetEnvironmentVariable("GAMESAVECLOUD_TEST_ROOT")==null)throw new IOException("Usa una carpeta aislada.");
        Directory.CreateDirectory(directory);var s=new Settings{Device="PC de prueba",Games=[new(){Name="Juego de prueba",Id=Store.GameId("Juego de prueba"),Exe="C:\\Demo\\game.exe",Folder="C:\\Demo\\Saves"}]};Store.Save(s);
        var w=new MainWindow();
        foreach(var tab in new[]{"Inicio","Partidas","Ajustes"}){w.Navigate(tab);w.root.Measure(new Size(1240,780));w.root.Arrange(new Rect(0,0,1240,780));w.root.UpdateLayout();var bmp=new RenderTargetBitmap(1240,780,96,96,PixelFormats.Pbgra32);bmp.Render(w.root);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var f=File.Create(Path.Combine(directory,tab+".png"));png.Save(f);}
    }
}



