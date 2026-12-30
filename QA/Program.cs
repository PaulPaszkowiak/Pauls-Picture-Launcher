using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

class QA
{
    [STAThread] static int Main(string[] args)
    {
        var run = Path.GetFullPath(args[0]);
        void Log(string value) => File.AppendAllText(Path.Combine(run,"ui.log"), value+"\n");
        var home = Path.Combine(run, "Data");
        Environment.SetEnvironmentVariable("PP_LOCAL_HOME", home);
        Directory.CreateDirectory(home);
        File.WriteAllText(Path.Combine(home, "settings.json"), "{\"German\":true}");
        var app = new Application();
        var shell = new Desktop.Shell([]){ShowInTaskbar=false, ShowActivated=false};
        var process = Process.GetCurrentProcess();
        Button ButtonNamed(string name) => (Button)shell.FindName(name);
        shell.ContentRendered+=async (_,_)=>{
            try
            {
                var ready=Stopwatch.StartNew();
                while(ButtonNamed("Action").Content==null){
                    if(ready.ElapsedMilliseconds>10000)throw new TimeoutException();
                    await Task.Delay(20);
                }
                var launch = DateTime.Now-process.StartTime;
                Log($"Launch to rendered catalog {launch.TotalMilliseconds:N0} ms");
                if(launch.TotalSeconds>3)throw new TimeoutException("startup");
                foreach(var width in new[]{830,1230})
                {
                    shell.Width=width;shell.Height=width==830?570:754;
                    await shell.Dispatcher.InvokeAsync(shell.UpdateLayout,DispatcherPriority.ApplicationIdle);
                    foreach(var name in new[]{"Home","Shelf","Queue","Account","Action","Manage"}){
                        var b=ButtonNamed(name);
                        var bounds=b.TransformToAncestor(shell).TransformBounds(new Rect(b.RenderSize));
                        if(bounds.Left<0||bounds.Right>shell.ActualWidth||bounds.Bottom>shell.ActualHeight||b.ActualWidth<=0)throw new Exception(name+" bounds");
                    }
                    foreach(double scale in new[]{1,1.25,1.5,1.75,2}){
                        var bmp=new RenderTargetBitmap((int)(shell.ActualWidth*scale),(int)(shell.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
                        bmp.Render(shell);
                        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
                        using var dest=File.Create(Path.Combine(run,$"w{width}-{scale*100}.png"));png.Save(dest);
                    }
                    Log("PASS bounds and five raster scales "+width);
                }
                var ms=new List<double>();
                for(int i=0;i<30;i++){
                    var sw=Stopwatch.StartNew();
                    var button=ButtonNamed(new[]{"Shelf","Queue","Home"}[i%3]);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await shell.Dispatcher.InvokeAsync(shell.UpdateLayout,DispatcherPriority.ApplicationIdle);
                    ms.Add(sw.Elapsed.TotalMilliseconds);
                }
                ms.Sort();Log($"30 navigation events p95 {ms[28]:F1} ms, max {ms.Last():F1} ms");
                if(ms[28]>=100)throw new TimeoutException("input");
                await Task.Delay(4000);
                process.Refresh();
                var start=process.TotalProcessorTime;
                var clock=Stopwatch.StartNew();
                Log("Idle sample starting");
                await Task.Delay(60000);
                process.Refresh();
                var usage=100*(process.TotalProcessorTime-start).TotalMilliseconds/clock.Elapsed.TotalMilliseconds/Environment.ProcessorCount;
                Log($"Idle 60 s CPU {usage:F3} %");
                if(usage>0.5)throw new Exception("CPU");
                Log("PASS");
                shell.Close();
            }catch(Exception e){Log(e.Message);app.Shutdown(1);}
        };
        return app.Run(shell);
    }
}
