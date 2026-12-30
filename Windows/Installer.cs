using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Paul’s Picture Launcher")]
[assembly: AssemblyProduct("Paul’s Picture Launcher")]
[assembly: AssemblyVersion(Build.Version)]
internal static class Installer
{
    const string Name = "Paul’s Picture Launcher";
    const string Owner = "PaulPaszkowiak.PictureLauncher.2026";
    static readonly string Self = Assembly.GetExecutingAssembly().Location;
    static readonly string Base = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Root = Path.Combine(Base,"Programs","PaulsPictureLauncher");
    static readonly string Reg = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PaulsPictureLauncher";
    static readonly string Pointer = Path.Combine(Root,"active");
    static readonly string Mark = Path.Combine(Root,".picture-owner");
    static readonly string Host = Path.Combine(Root,"Launcher.exe");
    static readonly string Menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),Name+".lnk");
    static readonly string Desk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Name+".lnk");
    static string VersionDir(string v){
        Version ver;
        if(!Version.TryParse(v,out ver)||ver.ToString(3)!=v)throw new InvalidDataException("Invalid version");
        return Path.Combine(Root,"v"+v);
    }
    static void Safe(string path){
        for(var p=new DirectoryInfo(path);p!=null;p=p.Parent)
            if((File.Exists(p.FullName)||Directory.Exists(p.FullName))&&(File.GetAttributes(p.FullName)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Linked installation path");
    }
    static string Child(string dir,string name){
        var path=Path.GetFullPath(Path.Combine(dir,name));
        if(!path.StartsWith(dir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||name.Contains(":"))throw new InvalidDataException();
        Safe(path);
        return path;
    }
    static void Own(){
        Safe(Mark);
        if(!File.Exists(Mark)||File.ReadAllText(Mark)!=Owner)throw new IOException("Unknown installation");
    }
    static void Put(string file,string content){
        Safe(file);
        var temp=file+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(temp,content);
        if(File.Exists(file)) File.Replace(temp,file,null);else File.Move(temp,file);
    }
    static string Hash(Stream stream){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    static string Hash(string file){using(var input=File.OpenRead(file))return Hash(input);}
    static Stream Resource(string name){return Assembly.GetExecutingAssembly().GetManifestResourceStream(name)??throw new InvalidDataException(name);}
    static string Current(){Safe(Pointer);return File.Exists(Pointer)?File.ReadAllText(Pointer):null;}
    static string Files(string version){return Path.Combine(VersionDir(version),"inventory.txt");}
    static void Check(string version){
        var dir=VersionDir(version);
        Safe(Files(version));
        var lines=File.ReadAllLines(Files(version));
        if(lines.Length<5||!lines.Any(x=>x.EndsWith(" PictureLauncher.exe")))throw new InvalidDataException();
        foreach(var line in lines){
            var file=Child(dir,line.Substring(65));
            if(!File.Exists(file)||Hash(file)!=line.Substring(0,64))throw new IOException("Installation verification failed");
        }
    }
    static Process Run(string version,string args){
        var dir=VersionDir(version);
        var info=new ProcessStartInfo(Child(dir,"PictureLauncher.exe"),args){UseShellExecute=false,WorkingDirectory=dir};
        var runtime=Child(dir,"runtime");
        info.EnvironmentVariables["DOTNET_ROOT_X64"]=runtime;
        info.EnvironmentVariables["DOTNET_ROOT"]=runtime;
        info.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"]="0";
        info.EnvironmentVariables["PP_LOCAL_HOME"]=Path.Combine(Base,"PaulsPictureLauncher","Data");
        return Process.Start(info);
    }
    static void VerifyStaged(string target){
        using(var src=Resource("payload")){
            if(Hash(src)!=Build.Digest)throw new InvalidDataException("Package hash mismatch");
            src.Position=0;
            using(var archive=new ZipArchive(src,ZipArchiveMode.Read)){
                var inventory=new List<string>();
                foreach(var entry in archive.Entries){
                    if(entry.Name.Length==0)continue;
                    var file=Child(target,entry.FullName);
                    using(var input=entry.Open()){
                        var digest=Hash(input);
                        if(!File.Exists(file)||Hash(file)!=digest)throw new InvalidDataException("Unexpected file in staged version");
                        inventory.Add(digest+" "+entry.FullName);
                    }
                }
                if(!File.ReadAllLines(Child(target,"inventory.txt")).SequenceEqual(inventory))throw new InvalidDataException("Inventory mismatch");
            }
        }
    }
    static void Health(string version){
        Check(version);
        using(var p=Run(version,"--health"))
            if(!p.WaitForExit(20000)||p.ExitCode!=0)throw new IOException("Startup test failed");
    }
    static void Link(string file,bool remove){
        Safe(file);
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(file);
        if(File.Exists(file)&&!String.Equals((string)link.TargetPath,Host,StringComparison.OrdinalIgnoreCase)){
            if(remove)return;
            throw new IOException("Shortcut already used");
        }
        if(remove){if(File.Exists(file))File.Delete(file);return;}
        link.TargetPath=Host;
        link.WorkingDirectory=Root;
        link.Description=Name;
        link.Save();
    }
    static void Register(string version,bool desktop){
        Link(Menu,false);
        if(desktop) Link(Desk,false);
        using(var key=Registry.CurrentUser.CreateSubKey(Reg)){
            key.SetValue("DisplayName",Name+" Beta");
            key.SetValue("DisplayVersion",version);
            key.SetValue("Publisher","Paul’s Picture");
            key.SetValue("InstallLocation",Root);
            key.SetValue("DisplayIcon",Host);
            key.SetValue("UninstallString","\""+Host+"\" --uninstall");
            key.SetValue("NoModify",1);key.SetValue("NoRepair",1);
        }
    }
    static void Install(bool desktop,bool fault){
        Safe(Root);
        if(!Directory.Exists(Root)){
            if(File.Exists(Menu)||File.Exists(Desk)||Registry.CurrentUser.OpenSubKey(Reg)!=null)throw new IOException("Existing shortcuts or registration");
            Directory.CreateDirectory(Root);Put(Mark,Owner);
        }
        Own();
        var previous=Current();
        if(previous!=null&&Version.Parse(previous)>Version.Parse(Build.Version))throw new InvalidOperationException("Downgrade blocked");
        var target=VersionDir(Build.Version);
        Safe(target);
        if(!Directory.Exists(target)){
            var stage=Child(Root,"stage-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            using(var src=Resource("payload")){
                if(Hash(src)!=Build.Digest)throw new InvalidDataException("Package hash mismatch");
                src.Position=0;
                using(var zip=new ZipArchive(src,ZipArchiveMode.Read)){
                    var files=new List<string>();
                    foreach(var entry in zip.Entries){
                        if(entry.Name.Length==0)continue;
                        var file=Child(stage,entry.FullName);
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        entry.ExtractToFile(file);
                        files.Add(Hash(file)+" "+entry.FullName);
                    }
                    File.WriteAllLines(Path.Combine(stage,"inventory.txt"),files);
                }
            }
            Directory.Move(stage,target);
        }
        VerifyStaged(target);
        Health(Build.Version);
        if(fault)throw new InvalidDataException("Simulated activation failure");
        Safe(Host);
        string stagedHost=Host+"."+Guid.NewGuid().ToString("N");
        string previousHost=Host+".previous";
        Safe(previousHost);
        using(var input=Resource("host"))
        using(var output=File.Open(stagedHost,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
        if(File.Exists(previousHost))throw new IOException("Previous launcher is still present. Start the installed launcher once.");
        bool replacing=File.Exists(Host);
        if(replacing)File.Move(Host,previousHost);
        try{
            File.Move(stagedHost,Host);
            Register(Build.Version,desktop);
            Put(Pointer,Build.Version);
        }catch{
            if(replacing){if(File.Exists(Host))File.Delete(Host);File.Move(previousHost,Host);}
            if(previous!=null)Register(previous,false);
            throw;
        }
    }
    static void ClearRetired(){
        var retired=Host+".previous";
        Safe(retired);
        if(File.Exists(retired)){
            try{File.Delete(retired);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    static void Remove(){
        ClearRetired();
        Own();
        using(var key=Registry.CurrentUser.OpenSubKey(Reg))
            if(key==null||(string)key.GetValue("InstallLocation")!=Root)throw new IOException("Registration mismatch");
        if(Hash(Self)!=Hash(Host))throw new IOException("Unexpected uninstaller");
        foreach(var dir in Directory.GetDirectories(Root,"v*")){
            Version v;
            if(!Version.TryParse(Path.GetFileName(dir).Substring(1),out v)||VersionDir(v.ToString())!=dir)continue;
            var list=Child(dir,"inventory.txt");
            if(!File.Exists(list))continue;
            var folders=new HashSet<string>();
            foreach(var line in File.ReadAllLines(list)){
                var file=Child(dir,line.Substring(65));
                if(File.Exists(file)&&Hash(file)==line.Substring(0,64))File.Delete(file);
                for(var folder=Path.GetDirectoryName(file);folder!=dir;folder=Path.GetDirectoryName(folder))folders.Add(folder);
            }
            File.Delete(list);
            foreach(var folder in folders.OrderByDescending(x=>x.Length))
                if(Directory.Exists(folder)&&!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
            if(!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
        }
        Link(Menu,true);Link(Desk,true);
        Registry.CurrentUser.DeleteSubKey(Reg);
        File.Delete(Host);File.Delete(Pointer);File.Delete(Path.Combine(Root,"automatic"));File.Delete(Mark);
        if(!Directory.EnumerateFileSystemEntries(Root).Any())Directory.Delete(Root);
    }
    [STAThread] static int Main(string[] args){
        bool test=args.Contains("--qa");
        bool update=args.Contains("--apply-update");
        bool hasPackage=Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("payload");
        try{
            if(!hasPackage&&Self.Equals(Host,StringComparison.OrdinalIgnoreCase)){Own();ClearRetired();}
            if(!hasPackage&&args.Length==0){
                Own();
                if(File.Exists(Path.Combine(Root,"automatic"))){
                    try{Updates.Apply(Current());}
                    catch(Exception){MessageBox.Show("Could not verify or install the update. Starting the installed version.",Name);}
                }
            }
            if(!hasPackage&&test&&args.Length==3&&args[1]=="--check-feed"){
                Own();return Updates.Apply(Current(),args[2])?0:15;
            }
            if(args.Length>=2&&args[0]=="--remove"){
                try{using(var parent=Process.GetProcessById(int.Parse(args[1])))if(!parent.WaitForExit(15000))return 14;}catch(ArgumentException){}
            }
            using(var gate=new Mutex(true,@"Local\PictureLauncherInstaller2026",out bool owner)){
                if(!owner)return 13;
                using(var check=Mutex.TryOpenExisting(@"Local\PaulsPictureDemoV01",out Mutex m)?m:null){
                    if(check!=null)throw new IOException("Close the launcher first.");
                }
                if(args.Contains("--uninstall")){
                    Own();
                    if(!test&&MessageBox.Show("Remove the launcher? Product data and settings will be kept.",Name,MessageBoxButtons.YesNo)!=DialogResult.Yes)return 0;
                    var tmp=Path.Combine(Path.GetTempPath(),"Picture-"+Guid.NewGuid().ToString("N")+".exe");
                    File.Copy(Self,tmp);
                    Process.Start(new ProcessStartInfo(tmp,"--remove "+Process.GetCurrentProcess().Id+(test?" --qa":"")){UseShellExecute=false});
                    return 0;
                }
                if(args.Contains("--remove")){
                    Own();Remove();return 0;
                }
                if(hasPackage){
                    if(!test&&!update&&MessageBox.Show("Install or update the Windows beta for this account?\n\n"+Root+"\n\nBeta 0.2.1 includes sample products and simulated login only.",Name,MessageBoxButtons.OKCancel)!=DialogResult.OK)return 0;
                    if(update) Own();
                    bool desktop=test||(!update&&!File.Exists(Desk)&&MessageBox.Show("Create a desktop shortcut?",Name,MessageBoxButtons.YesNo)==DialogResult.Yes);
                    Install(desktop,args.Contains("--fault")&&test);
                    ClearRetired();
                    if(test||update)return 0;
                    if(!String.IsNullOrEmpty(Build.PublicKey)){
                        var automatic=Path.Combine(Root,"automatic");
                        if(MessageBox.Show("Check GitHub at launch and automatically install verified preview updates? GitHub receives your connection information. Run Setup again to change this.",Name,MessageBoxButtons.YesNo)==DialogResult.Yes)Put(automatic,"enabled");
                        else if(File.Exists(automatic))File.Delete(automatic);
                    }
                }
                Own();var version=Current();
                if(test){Health(version);return 0;}
                Run(version,"").Dispose();
                return 0;
            }
        }catch(Exception e){
            if(!test&&!update)MessageBox.Show(e.Message,Name,MessageBoxButtons.OK,MessageBoxIcon.Error);
            else Console.Error.WriteLine(e.GetType().Name+": "+e.Message);
            return 1;
        }
    }
}

