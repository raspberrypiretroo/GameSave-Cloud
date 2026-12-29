using System.Windows;
using System.IO;
namespace GameSaveCloud;
public partial class App : Application
{
    async void OnStartup(object sender,StartupEventArgs e)
    {
        if(e.Args.Length==2&&e.Args[0]=="--apply-update"){try{await LauncherUpdates.Apply(e.Args[1]);Shutdown(0);}catch(Exception ex){MessageBox.Show(ex.Message,"GameSave Cloud");Shutdown(1);}return;}
        if(e.Args.Length==2&&e.Args[0]=="--self-test"){try{await CoreTests.Run(e.Args[1]);Shutdown(0);}catch(Exception ex){File.WriteAllText(e.Args[1],ex.ToString());Shutdown(1);}return;}
        if(e.Args.Length==2&&e.Args[0]=="--update-check-test"){try{UpdateTests.Run(e.Args[1]);Shutdown(0);}catch(Exception ex){File.WriteAllText(e.Args[1],ex.ToString());Shutdown(1);}return;}
        if(e.Args.Length==2&&e.Args[0]=="--ui-check"){try{GameSaveCloud.MainWindow.UiCheck(e.Args[1]);Shutdown(0);}catch(Exception ex){File.WriteAllText(e.Args[1]+".error",ex.ToString());Shutdown(1);}return;}

        var mutex=new Mutex(true,@"Local\GameSaveCloud-v1",out bool created);

        if(!created){try{created=mutex.WaitOne(0);}catch(AbandonedMutexException){created=true;}}
        if(!created){mutex.Dispose();MessageBox.Show("GameSave Cloud ya está abierto.");Shutdown();return;}
        Exit+=(_,_)=>{mutex.ReleaseMutex();mutex.Dispose();};
        try{var window=new MainWindow();MainWindow=window;window.Show();}catch(Exception ex){MessageBox.Show(ex.Message,"GameSave Cloud");Shutdown(1);}
    }
}

