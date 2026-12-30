using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

// The update feed contains only version, size and digest. No remote commands or paths.
internal static class Updates
{
    internal const string Project="PaulPaszkowiak/Pauls-Picture-Launcher";
    const string Channel="pp-launcher-preview";
    static string Request(string url,string dest,int maximum){
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.AllowAutoRedirect=false;
        req.Timeout=10000;
        req.ReadWriteTimeout=20000;
        req.UserAgent="PaulsPictureLauncher/0.2";
        for(int hops=0;hops<4;hops++){
            using(var response=(HttpWebResponse)req.GetResponse()){
                if((int)response.StatusCode>=300&&(int)response.StatusCode<400){
                    var next=new Uri(req.RequestUri,response.Headers["Location"]);
                    if(next.Scheme!="https"||!next.IsDefaultPort||!(next.Host=="github.com"||next.Host=="release-assets.githubusercontent.com"||next.Host=="objects.githubusercontent.com"))
                        throw new InvalidDataException();
                    req=(HttpWebRequest)WebRequest.Create(next);
                    req.AllowAutoRedirect=false;
                    req.Timeout=10000;
                    req.ReadWriteTimeout=20000;
                    req.UserAgent="PaulsPictureLauncher/0.2";
                    continue;
                }
                if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>maximum)throw new IOException();
                using(var data=response.GetResponseStream())
                using(Stream output=dest==null?(Stream)new MemoryStream():File.Open(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    byte[] buf=new byte[65536];int count;
                    while((count=data.Read(buf,0,buf.Length))>0){
                        if(output.Length+count>maximum)throw new IOException();
                        output.Write(buf,0,count);
                    }
                    return dest==null?Encoding.ASCII.GetString(((MemoryStream)output).ToArray()):null;
                }
            }
        }
        throw new IOException();
    }
    static string[] Verify(string feed,string current){
        var lines=feed.Trim().Split('\n');
        if(lines.Length!=2||String.IsNullOrEmpty(Build.PublicKey))throw new InvalidDataException();
        using(var rsa=new RSACryptoServiceProvider()){
            rsa.PersistKeyInCsp=false;
            rsa.FromXmlString(Build.PublicKey);
            if(!rsa.VerifyData(Encoding.ASCII.GetBytes(lines[0]),"SHA256",Convert.FromBase64String(lines[1])))throw new CryptographicException();
        }
        var fields=lines[0].Split('|');
        if(fields.Length!=5||fields[0]!=Channel||fields[3].Length!=64||long.Parse(fields[4])<=DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new InvalidDataException();
        var version=Version.Parse(fields[1]);
        if(version.ToString(3)!=fields[1]||int.Parse(fields[2])<1||int.Parse(fields[2])>300000000)throw new InvalidDataException();
        return version>Version.Parse(current)?fields:null;
    }
    internal static bool Apply(string current,string demoDir=null){
        if(String.IsNullOrEmpty(Build.PublicKey))return false;
        string releases="https://github.com/"+Project+"/releases/download/";
        string feed=demoDir==null?Request(releases+Channel+"/channel.txt",null,2048):File.ReadAllText(Path.Combine(demoDir,"channel.txt"));
        var fields=Verify(feed,current);
        if(fields==null)return false;
        var path=Path.Combine(Path.GetTempPath(),"Picture-Update-"+Guid.NewGuid().ToString("N")+".exe");
        try{
            if(demoDir==null)Request(releases+"launcher-v"+fields[1]+"/Setup.exe",path,int.Parse(fields[2]));
            else File.Copy(Path.Combine(demoDir,"Setup.exe"),path);
            using(var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var sha=SHA256.Create()){
                if(input.Length!=int.Parse(fields[2])||BitConverter.ToString(sha.ComputeHash(input)).Replace("-","")!=fields[3])throw new InvalidDataException();
                using(var child=Process.Start(new ProcessStartInfo(path,"--apply-update"){UseShellExecute=false}))
                    if(!child.WaitForExit(90000)||child.ExitCode!=0)throw new IOException("Update was not activated");
            }
            return true;
        }finally{if(File.Exists(path))File.Delete(path);}
    }
}

