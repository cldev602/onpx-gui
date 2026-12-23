// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Onpx {
    internal static class Tests {
        static Host host;
        static void Require(bool value,string what){if(!value)throw new Exception(what);}
        static void Snap(string name) {
            var w=host.Window;
            w.UpdateLayout();
            var target=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
            target.Render(w);
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(target));
            using(var s=File.Create("build/"+name+".png"))enc.Save(s);
        }
        static void Click(string name)=>host.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task Check(string dir) {
            host=new Host();
            var win=host.Window;
            win.WindowStartupLocation=WindowStartupLocation.Manual;
            win.Left=-25000;win.Top=-25000;win.ShowInTaskbar=false;win.ShowActivated=false;
            win.Show();win.UpdateLayout();
            await Task.Delay(100);
            Snap("empty");
            var aboutChecked=false;
            var inspectAbout=win.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(()=>{
                Window about=win.OwnedWindows.Cast<Window>().Single();
                try {
                    var controls=((StackPanel)about.Content).Children;
                    aboutChecked=controls.OfType<TextBlock>().Any(x=>x.Text.Contains("0.1.0-alpha") && x.Text.Contains("cldev602")) &&
                        controls.OfType<StackPanel>().Single().Children.OfType<Button>().Any(b=>b.Content.ToString()=="Open licenses");
                } finally { about.Close(); }
            }));
            Click("Help");
            await inspectAbout;
            Require(aboutChecked,"About dialog, publisher and licenses");
            var data=Path.GetFullPath("build/fixtures");
            string sub=Path.Combine(dir,"여행 2026");
            Directory.CreateDirectory(sub);
            foreach(var f in Directory.GetFiles(data))
                File.Copy(f,Path.Combine(Path.GetExtension(f)==".jpg"?sub:dir,Path.GetFileName(f)));
            var pics=Directory.GetFiles(dir,"*",SearchOption.AllDirectories);
            var original=pics.ToDictionary(x=>x,File.ReadAllBytes);
            string png=Path.Combine(dir,"photo.png");
            // Two inputs have the same stem. There is also a previously created file.
            string output=Path.Combine(dir,"ONPX Output");
            Directory.CreateDirectory(output);
            var existing=Path.Combine(output,"photo.onpx");
            File.WriteAllText(existing,"DO NOT REPLACE");
            var flat=new Scan(new[]{dir},false,null,CancellationToken.None);
            Require(flat.Items.Count==pics.Length-1,"shallow scan");
            await host.Accept(new[]{png},false);
            Require(host.Get<Image>("Picture").Source!=null,"PNG display");
            Click("Plus");Click("Rotate");Click("Fit");Click("Backdrop");
            Click("Gallery");
            for(int i=0;i<100 && host.Get<StackPanel>("Thumbs").Children.Cast<Button>().Count(b=>((Image)((Border)b.Content).Child).Source!=null)<6;i++)await Task.Delay(60);
            Require(host.Get<StackPanel>("Thumbs").Children.Cast<Button>().Count(b=>((Image)((Border)b.Content).Child).Source!=null)==6,"nearby previews");
            await Task.Delay(100);
            Snap("view");
            Click("Gallery");
            foreach(string f in pics.Where(f=>!f.EndsWith("bad.onpx"))) {
                var bmp=await Task.Run(()=>Codec.Preview(f,CancellationToken.None));
                Require(bmp.PixelWidth>1 && bmp.PixelHeight>1,"preview "+f);
                if(f.EndsWith(".jpg")) Require(bmp.PixelWidth==240 && bmp.PixelHeight==360,"EXIF orientation");
            }
            await host.Accept(new[]{dir,png},true);
            Require(host.shown.Count==pics.Length,"recursive deduplication");
            host.Get<RadioButton>("Encode").IsChecked=true;
            Require(host.shown.Count==pics.Count(f=>!f.EndsWith(".onpx")),"encode filter");
            host.Get<RadioButton>("Decode").IsChecked=true;
            Require(host.shown.Count==2,"restore filter");
            host.Get<RadioButton>("Smart").IsChecked=true;
            var skip=host.Get<CheckBox>("SkipLarger");
            Require(skip.IsChecked==true,"skip larger default");
            Require(win.FindName("Cpu")==null,"no CPU encoder");
            Require(host.Get<TextBlock>("Dest").Text.StartsWith("Same folder"),"default destination");
            await host.Start();
            var jpg=host.shown.Single(x=>x.Name=="travel.jpg");
            var photo=host.shown.Single(x=>x.Name=="photo.png");
            var restored=host.shown.Single(x=>x.Name=="demo.onpx");
            Require(jpg.State=="Skipped" && jpg.Output==null && !File.Exists(Path.Combine(sub,"travel.onpx")),jpg.Hint);
            Require(photo.Output==Path.Combine(dir,"photo.onpx"),photo.Hint);
            Require(restored.Output==Path.Combine(dir,"demo.png") && new FileInfo(restored.Output).Length>new FileInfo(restored.Source).Length,"restore even when larger");
            Require(!Directory.Exists(Path.Combine(sub,"ONPX Output")),"no output subfolder");
            Snap("skipped");
            await host.Accept(new[]{dir},true);
            Require(host.shown.Count==pics.Length && host.shown.Single(x=>x.Name=="travel.jpg").State=="Skipped","rescan excludes generated files");
            var first=File.ReadAllBytes(photo.Output);
            Require(first[5]==1,"Standard profile");
            skip.IsChecked=false;
            Require(host.shown.Single(x=>x.Name=="travel.jpg").State=="Ready","retry skipped files");

            await host.Start();
            win.UpdateLayout();await Task.Delay(200);Snap("converted");
            win.Width=900;win.Height=570;await Task.Delay(150);Snap("compact");
            foreach(var it in host.shown) {
                Console.WriteLine(it.Name+" "+it.State+" "+it.Outcome);
                if(it.Name=="bad.onpx"){Require(it.State=="Failed" && it.Output==null,"reject damaged");continue;}
                Require(it.Output!=null && File.Exists(it.Output),it.Name+" "+it.Hint);
                Require(Path.GetDirectoryName(it.Output)==it.Folder,"beside original");
                if(it.Name=="photo.webp")Require(Path.GetFileName(it.Output)=="photo (2).onpx","duplicate stem");
                if(it.Name.EndsWith(".jpg")){
                    Require(it.Output.Contains("여행 2026"),"relative folder preservation");
                    var oriented=Codec.Preview(it.Output,CancellationToken.None);
                    Require(oriented.PixelWidth==240 && oriented.PixelHeight==360,"ONPX EXIF orientation");
                }
                var check=new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine","onpx.exe"),
                    "verify \""+(it.Decode?it.Source:it.Output)+"\" \""+(it.Decode?it.Output:it.Source)+"\"") {UseShellExecute=false,CreateNoWindow=true};
                using(var proc=Process.Start(check)){proc.WaitForExit();Require(proc.ExitCode==0,"verification");}
            }
            Require(File.ReadAllText(existing)=="DO NOT REPLACE","existing output");
            Require(first.SequenceEqual(File.ReadAllBytes(photo.Output)),"existing ONPX protected");
            Require(Directory.GetFiles(dir,".onpx-*",SearchOption.AllDirectories).Length==0,"no unfinished streams");
            Require(Directory.GetFiles(dir,"*.png",SearchOption.AllDirectories).Length==pics.Count(f=>f.EndsWith(".png"))+1,"only explicit restore produces PNG");
            var restore=new Item(photo.Output,dir);
            await Task.Run(()=>Codec.Convert(restore,true));
            Require(restore.Output==Path.Combine(dir,"photo (2).png"),"restore collision");
            var beforeCustom=new Scan(new[]{dir},true,null,CancellationToken.None).Items.Count;
            var custom=Path.Combine(dir,"custom");
            var duplicate=new Item(png,dir);
            await Task.Run(()=>Codec.Convert(duplicate,false,custom));
            Require(duplicate.Output==Path.Combine(custom,"photo.onpx"),"custom output");
            Require(new Scan(new[]{dir},true,custom,CancellationToken.None).Items.Count==beforeCustom,"exclude custom");
            foreach(var pair in original) Require(pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key)),"original changed");
            await host.Accept(new[]{duplicate.Output},false);
            Require(host.Get<Image>("Picture").Source!=null,"open converted file");
            var cts=new CancellationTokenSource();
            cts.Cancel();
            try {new Scan(new[]{dir},true,null,cts.Token);throw new Exception("scan cancellation");}
            catch(OperationCanceledException){}
            win.Close();
            Console.WriteLine("PASS: viewer, queue, file integrity, nested directories, conflicts, errors and custom output");
        }
        [STAThread] public static int Main(){
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var dir=Path.Combine(Path.GetTempPath(),"onpx-gui-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            app.Startup+=async delegate {
                try {await Check(dir);app.Shutdown(0);}
                catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}
            };
            try {return app.Run();}
            finally {Directory.Delete(dir,true);}
        }
    }
}
