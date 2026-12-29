using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;

namespace GameSaveCloud;

internal sealed class ArtworkPicker : Window
{
    readonly GameEntry game;
    readonly Settings cfg;
    readonly TextBox query=new();
    readonly ComboBox matches=new(), kinds=new();
    readonly WrapPanel results=new();
    readonly Image preview=new(){Height=270,Stretch=Stretch.Uniform};
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,4)};
    readonly StackPanel root=new();
    bool busy;
    internal bool Changed {get;private set;}
    ArtKind Kind=>kinds.SelectedIndex==1?ArtKind.Hero:ArtKind.Portrait;
    static Brush C(string color)=>(Brush)new BrushConverter().ConvertFromString(color)!;
    Button B(string text,Action action,bool primary=false)
    {
        var b=new Button{Content=text,Padding=new Thickness(13,9,13,9),Margin=new Thickness(0,4,8,4),Background=C(primary?"#087E87":"#25364B"),Foreground=Brushes.White,BorderBrush=C("#43566C"),Cursor=Cursors.Hand};
        b.Click+=(_,_)=>action();return b;
    }
    TextBlock T(string s,int size=15)=>new(){Text=s,FontSize=size,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,8)};
    internal ArtworkPicker(Window owner,GameEntry game,Settings cfg)
    {
        this.game=game;this.cfg=cfg;Owner=owner;Title="Carátulas · "+game.Name;Width=990;Height=740;MinWidth=650;MinHeight=530;WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=C("#0C1320");Foreground=Brushes.White;
        var dock=new DockPanel{Margin=new Thickness(20)};Content=dock;DockPanel.SetDock(root,Dock.Top);dock.Children.Add(root);
        root.Children.Add(T("Personaliza "+game.Name,25));
        root.Children.Add(T("SteamGridDB · Busca un juego y elige una imagen para tu biblioteca."));
        var line=new WrapPanel();root.Children.Add(line);query.Text=game.Name;query.Width=300;query.Margin=new Thickness(0,4,8,4);query.Padding=new Thickness(8);line.Children.Add(query);
        line.Children.Add(B("Buscar juegos",()=>_=Work(Search),true));
        line.Children.Add(B("Obtener clave API",()=>Open("https://www.steamgriddb.com/profile/preferences/api")));
        var filters=new WrapPanel();root.Children.Add(filters);matches.Width=300;matches.Margin=new Thickness(0,4,8,4);filters.Children.Add(matches);
        kinds.Items.Add("Carátula vertical");kinds.Items.Add("Fondo panorámico");kinds.SelectedIndex=0;kinds.Width=165;kinds.Margin=new Thickness(0,4,8,4);filters.Children.Add(kinds);
        filters.Children.Add(B("Ver imágenes",()=>_=Work(LoadImages),true));
        filters.Children.Add(B("Importar imagen local",Import));
        var footer=new DockPanel();DockPanel.SetDock(footer,Dock.Bottom);dock.Children.Add(footer);var close=B("Cerrar",Close);DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);status.Foreground=C("#A9B9CD");footer.Children.Add(status);
        var main=new Grid();main.ColumnDefinitions.Add(new(){Width=new GridLength(200)});main.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});dock.Children.Add(main);
        var current=new StackPanel{Margin=new Thickness(0,8,16,0)};main.Children.Add(current);current.Children.Add(T("Imagen actual",17));current.Children.Add(preview);
        var scroller=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=results};Grid.SetColumn(scroller,1);main.Children.Add(scroller);
        kinds.SelectionChanged+=(_,_)=>{results.Children.Clear();UpdatePreview();if(matches.SelectedItem is ArtGame&&!busy)_=Work(LoadImages);};
        query.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)_=Work(Search);};
        Closing+=(_,e)=>{if(busy)e.Cancel=true;};
        UpdatePreview();status.Text=cfg.ArtworkKey.Length==0?"Configura y guarda tu clave API en Ajustes; también puedes importar una imagen local.":"Busca por el título original si el nombre del port no coincide.";
        Loaded+=(_,_)=>{if(cfg.ArtworkKey.Length>0)_=Work(Search);};
    }
    void UpdatePreview()=>preview.Source=Artwork.Cached(game.Id,Kind);
    void Open(string url){try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}catch(Exception e){status.Text=e.Message;}}
    void Import(){try{var dlg=new Microsoft.Win32.OpenFileDialog{Filter="Imágenes|*.png;*.jpg;*.jpeg;*.bmp;*.webp",CheckFileExists=true};if(dlg.ShowDialog(this)==true){Artwork.Import(game.Id,Kind,dlg.FileName);Changed=true;UpdatePreview();status.Text="Imagen guardada.";} }catch(Exception e){status.Text=e.Message;}}
    async Task Work(Func<Task> action)
    {
        if(busy)return;busy=true;root.IsEnabled=results.IsEnabled=false;status.Text="Consultando SteamGridDB…";
        try{await action();}catch(Exception e){status.Text=e.Message;}finally{busy=false;root.IsEnabled=results.IsEnabled=true;}
    }
    async Task Search()
    {
        results.Children.Clear();matches.ItemsSource=null;
        if(string.IsNullOrWhiteSpace(query.Text))throw new IOException("Escribe un nombre de juego.");
        var list=await Artwork.Search(cfg.ArtworkKey,query.Text.Trim());matches.ItemsSource=list;
        var exact=ExplorerArtwork.Exact(list,query.Text.Trim());matches.SelectedItem=exact??list.FirstOrDefault();
        if(list.Count==0){status.Text="No hay coincidencias. Prueba otro nombre.";return;}
        if(exact!=null)await LoadImages();else status.Text=list.Count+" coincidencias. Selecciona el juego correcto y pulsa Ver imágenes.";
    }
    async Task LoadImages()
    {
        if(matches.SelectedItem is not ArtGame found)throw new IOException("Selecciona un juego.");
        results.Children.Clear();var kind=Kind;var list=await Artwork.Results(cfg.ArtworkKey,found.Id,kind);
        var thumbnails=new List<(ArtResult Item,Image Image)>();
        foreach(var item in list)
        {
            var image=new Image{Height=kind==ArtKind.Portrait?158:108,Stretch=Stretch.Uniform};
            var panel=new StackPanel();panel.Children.Add(image);panel.Children.Add(T(item.Width+" × "+item.Height,12));
            var button=B("",()=>_=Work(async()=>{var bytes=await Artwork.Download(item.Url);Artwork.Save(game.Id,kind,bytes);Changed=true;UpdatePreview();status.Text="Imagen guardada · "+game.Name;}));button.Content=panel;button.Width=kind==ArtKind.Portrait?125:200;button.ToolTip="Guardar esta imagen";results.Children.Add(button);thumbnails.Add((item,image));
        }
        using var limit=new SemaphoreSlim(4);
        await Task.WhenAll(thumbnails.Select(async t=>{await limit.WaitAsync();try{t.Image.Source=Artwork.Decode(await Artwork.Download(t.Item.Thumb),240);}catch{try{t.Image.Source=Artwork.Decode(await Artwork.Download(t.Item.Url),240);}catch{t.Image.ToolTip="Vista previa no disponible";}}finally{limit.Release();}}));
        status.Text=list.Count==0?"No hay imágenes de este tipo.":"Pulsa una de las "+list.Count+" imágenes para guardarla.";
    }
}
