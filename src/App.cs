// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

[assembly: AssemblyTitle("ONPX")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]
[assembly: AssemblyCompany("cldev602")]
[assembly: AssemblyCopyright("Copyright (c) 2026 cldev602 and ONPX contributors")]
[assembly: AssemblyProduct("ONPX GUI")]
[assembly: AssemblyInformationalVersion("0.1.0-alpha")]

namespace Onpx {
    internal partial class Host {
        [STAThread] static void Main(string[] args) {
            var app=new Application();
            try {
                var host=new Host();
                host.Window.Loaded+=async delegate {
                    try {
                        bool queue=args.FirstOrDefault()=="--convert";
                        var paths=args.Skip(queue?1:0).Where(x=>!String.IsNullOrWhiteSpace(x)).ToArray();
                        await host.Accept(paths,queue);
                    } catch(Exception e) { host.Message(e.Message); }
                };
                app.Run(host.Window);
            } catch(Exception ex) { MessageBox.Show(ex.GetBaseException().Message,"ONPX"); }
        }

        public Window Window;
        internal T Get<T>(string name) where T:class => (T)Window.FindName(name);
        Button B(string id)=>Get<Button>(id);
        FrameworkElement E(string id)=>Get<FrameworkElement>(id);
        TextBlock T(string id)=>Get<TextBlock>(id);
        void Visible(string id,bool on) => E(id).Visibility=on?Visibility.Visible:Visibility.Collapsed;
        void Click(string id,Action handler) => B(id).Click+=delegate { handler(); };
        void Message(string message) {
            T("Status").Text=message.Replace("\r","").Replace("\n","   ");
            T("Status").ToolTip=message;
        }
        Brush Brush(string key) => (Brush)Window.Resources[key];
        void Highlight(string id,bool active) {
            B(id).Background=active?new SolidColorBrush(Color.FromRgb(48,69,61)):Brushes.Transparent;
            B(id).Foreground=active?Brush("Mint"):Brush("Muted");
        }
        bool batch,busy,full;
        string current;
        List<string> photos=new List<string>();
        int index,angle,background;
        double zoom=1, dx,dy;
        bool fit=true;
        Point start;
        double initialX, initialY;
        CancellationTokenSource preview;
        Border paper;
        Canvas plane;
        Image image;
        Grid stage;
        WindowState lastState;
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value,int size);
        [DllImport("shlwapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int StrCmpLogicalW(string a,string b);
        public Host() {
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window=(Window)XamlReader.Load(stream);
            Window.SourceInitialized+=delegate { int on=1; DwmSetWindowAttribute(new WindowInteropHelper(Window).Handle,20,ref on,4); };
            plane=Get<Canvas>("Plane"); paper=Get<Border>("Paper"); image=Get<Image>("Picture"); stage=Get<Grid>("Stage");
            InitBatch();
            Click("ViewerTab",()=>Tab(false));
            Click("ConvertTab",async ()=> {
                Tab(true);
                if(roots.Count==0 && current!=null) await Add(new[]{current});
            });
            Click("OpenFiles",PickFiles); Click("Choose",PickFiles);
            Click("OpenFolder",PickFolder); Click("ChooseDir",PickFolder);
            Click("Prev",()=>Move(-1)); Click("Next",()=>Move(1));
            Click("Minus",()=>Zoom(zoom/1.25)); Click("Plus",()=>Zoom(zoom*1.25));
            Click("Actual",()=>Zoom(ActualScale())); Click("Fit",Fit);
            Click("Rotate",Rotate); Click("Backdrop",Background); Click("Full",Fullscreen);
            Click("Reveal",()=>Reveal(current));
            Click("Gallery",ToggleStrip);
            Click("Export",Export);
            Click("Help",Help);
            Window.PreviewKeyDown+=Keys;
            Window.Closing+=(o,e)=>{
                if(busy) { e.Cancel=true; Message("Stop the conversion or wait for the current file before closing.");return; }
                preview?.Cancel();
                thumbsRequest?.Cancel();
            };
            Window.PreviewDragOver+=(o,e)=>{
                e.Effects=!busy && e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                e.Handled=true;
            };
            Window.PreviewDrop+=async (o,e)=>{
                e.Handled=true;
                if(!busy && e.Data.GetData(DataFormats.FileDrop) is string[] paths) await Accept(paths,batch || paths.Length>1 || paths.Any(Directory.Exists));
            };
            stage.SizeChanged+=delegate { if(fit) Fit(); else Layout(); };
            plane.MouseWheel+=(o,e)=>{ if(image.Source!=null) Zoom(zoom*(e.Delta>0?1.18:1/1.18),e.GetPosition(plane)); };
            plane.MouseLeftButtonDown+=(o,e)=>{
                if(image.Source==null) return;
                if(e.ClickCount==2){ Fullscreen();return; }
                start=e.GetPosition(plane); initialX=dx; initialY=dy; plane.CaptureMouse();
            };
            plane.MouseMove+=(o,e)=>{
                if(!plane.IsMouseCaptured)return;
                var pos=e.GetPosition(plane);
                dx=initialX+pos.X-start.X; dy=initialY+pos.Y-start.Y; Layout();
            };
            plane.MouseLeftButtonUp+=delegate {plane.ReleaseMouseCapture();};
            Tab(false);
        }
        void Help() {
            var panel=new StackPanel{ Margin=new Thickness(24) };
            var dialog=new Window {
                Title="About ONPX GUI",Owner=Window,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,
                Width=520,Background=Window.Background,Foreground=Window.Foreground,Content=panel
            };
            void Line(string text,int size=14,int gap=6,bool muted=false) {
                panel.Children.Add(new TextBlock {
                    Text=text,FontSize=size,Margin=new Thickness(0,gap,0,0),TextWrapping=TextWrapping.Wrap,
                    Foreground=muted?Brush("Muted"):Window.Foreground
                });
            }
            Line("ONPX GUI",22,0);
            var version=Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            Line(version.InformationalVersion+"   /   Standard GPU   /   by cldev602",13,4,true);
            Line("Keyboard shortcuts",16,20);
            Line("Ctrl+O    Open files       Ctrl+Shift+O    Open folder");
            Line("Left / Right    Browse       Home / End    First / last");
            Line("G    Thumbnails       F11    Full screen       Esc    Return");
            Line("Wheel    Zoom       Drag    Pan       1    Actual pixels       0    Fit");
            Line("R    Rotate preview       B    Change backdrop");
            Line("Ctrl+S    Save a copy       Ctrl+C    Copy decoded image");
            Line("Drop a folder into Convert for batch processing. Originals stay in place. Rotation and backdrop changes only affect the preview.",13,18,true);
            Line("ONPX codec 0.1.0-alpha. This software is based in part on the work of the Independent JPEG Group.",12,14,true);
            var actions=new StackPanel{Orientation=System.Windows.Controls.Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,20,0,0)};
            var notices=new Button{ Content="Open licenses",Style=(Style)Window.Resources[typeof(Button)] };
            notices.Click+=delegate {Reveal(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"notices"));};
            var close=new Button{ Content="Close",IsCancel=true,IsDefault=true,Style=(Style)Window.Resources["Action"] };
            close.Click+=delegate {dialog.Close();};
            actions.Children.Add(notices);actions.Children.Add(close);panel.Children.Add(actions);
            dialog.ShowDialog();
        }
        void Reveal(string path) {
            try {
                if(Directory.Exists(path)) Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
                else if(File.Exists(path)) Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,\""+path+"\"");
            } catch(Exception e) { Message(e.Message); }
        }
        void Tab(bool convert) {
            if(busy)return;
            if(full && convert) Fullscreen();
            batch=convert;
            Visible("Viewer",!batch); Visible("Batch",batch);
            UpdateStrip();
            Highlight("ViewerTab",!batch); Highlight("ConvertTab",batch);
            T("OpenLabel").Text=batch?"Add files":"Open files"; T("FolderLabel").Text=batch?"Add folder":"Open folder";
            Window.Title=batch?"Convert  ·  ONPX":current==null?"ONPX":Path.GetFileName(current)+"  ·  ONPX";
            if(batch) { Refresh();Message("Double-click a row to view the image. Hover for details."); }
            else Info();
        }
        async void PickFiles() {
            var dlg=new OpenFileDialog {Multiselect=true,Filter="Supported images|*.onpx;*.png;*.webp;*.jpg;*.jpeg;*.avif|ONPX|*.onpx"};
            if(dlg.ShowDialog(Window)==true) await Accept(dlg.FileNames,batch || dlg.FileNames.Length>1);
        }
        sealed class DialogOwner : System.Windows.Forms.IWin32Window {
            public IntPtr Handle {get;}
            public DialogOwner(Window window){Handle=new WindowInteropHelper(window).Handle;}
        }
        string Folder(string title) {
            using(var dlg=new System.Windows.Forms.FolderBrowserDialog {Description=title,ShowNewFolderButton=true})
                return dlg.ShowDialog(new DialogOwner(Window))==System.Windows.Forms.DialogResult.OK?dlg.SelectedPath:null;
        }
        async void PickFolder() {
            var dir=Folder(batch?"Add a folder to convert":"View images in this folder");
            if(dir!=null) await Accept(new[]{dir},batch);
        }
        public async Task Accept(string[] paths,bool convert) {
            if(busy || paths.Length==0)return;
            try {
                if(convert || paths.Length>1) {Tab(true); await Add(paths);return;}
                string p=Path.GetFullPath(paths[0]);
                bool dir=Directory.Exists(p);
                if(!dir && (!File.Exists(p)||!Scan.Supports(p))) {Message("Choose an ONPX, PNG, WebP, JPEG or AVIF image.");return;}
                Tab(false);
                var list=Directory.EnumerateFiles(dir?p:Path.GetDirectoryName(p)).Where(Scan.Supports).ToList();
                list.Sort(StrCmpLogicalW);
                if(list.Count==0){ Message("No supported images in this folder. Use Convert to include subfolders."); return; }
                photos=list;
                index=dir?0:Math.Max(0,list.FindIndex(f=>String.Equals(f,p,StringComparison.OrdinalIgnoreCase)));
                await Show();
            } catch(Exception e) {Message(e.Message);}
        }
        async void Move(int direction) {
            if(photos.Count==0 || busy)return;
            index=(index+direction+photos.Count)%photos.Count;
            await Show();
        }
        async Task Show() {
            preview?.Cancel();
            var request=preview=new CancellationTokenSource();
            var p=current=photos[index];
            Visible("Empty",false); Visible("Controls",!full);
            image.Source=null;paper.Width=paper.Height=0;
            B("Export").IsEnabled=false;
            B("Prev").IsEnabled=B("Next").IsEnabled=photos.Count>1;
            T("Count").Text=(index+1)+" / "+photos.Count;
            UpdateStrip();
            T("Problem").Text="Opening…";
            Window.Title=Path.GetFileName(p)+"  ·  ONPX";
            B("Export").Content=p.EndsWith(".onpx",StringComparison.OrdinalIgnoreCase)?"Export PNG":"Save ONPX";
            Message(p);
            try {
                var pic=await Task.Run(()=>Codec.Preview(p,request.Token));
                if(preview!=request) return;
                angle=0;image.LayoutTransform=Transform.Identity;
                image.Source=pic;T("Problem").Text="";B("Export").IsEnabled=true;
                Fit();Info();
            } catch(Exception e) {
                if(preview==request){T("Problem").Text="Unable to open image\n\n"+e.Message;Message("The file may be damaged or unsupported.");}
            } finally {if(preview==request)preview=null;request.Dispose();}
        }
        void Info() {
            if(current==null){ Message("Open a single image to view it. Drop multiple files or folders to convert.");return; }
            if(image.Source is BitmapSource pic) {
                var f=new FileInfo(current);
                Message(f.Name+"     ·     "+pic.PixelWidth+" × "+pic.PixelHeight+"     ·     "+(f.Exists?Codec.Size(f.Length):"File moved")+(angle==0?"":"     ·     Preview rotated"));
            }
        }
        double ActualScale()=>1.0/VisualTreeHelper.GetDpi(Window).DpiScaleX;
        double Width=>image.Source is BitmapSource pic?(angle%180==0?pic.PixelWidth:pic.PixelHeight):1;
        double Height=>image.Source is BitmapSource pic?(angle%180==0?pic.PixelHeight:pic.PixelWidth):1;
        void Fit() {
            fit=true;dx=dy=0;
            zoom=Math.Min(8*ActualScale(),Math.Min(Math.Max(1,plane.ActualWidth-12)/Width,Math.Max(1,plane.ActualHeight-12)/Height));
            Layout();
        }
        void Layout() {
            if(image.Source==null)return;
            double w=Width*zoom,h=Height*zoom;
            double mx=Math.Max(0,(w-plane.ActualWidth)/2),my=Math.Max(0,(h-plane.ActualHeight)/2);
            dx=Math.Max(-mx,Math.Min(mx,dx));dy=Math.Max(-my,Math.Min(my,dy));
            paper.Width=w;paper.Height=h;
            plane.Cursor=mx>0||my>0?Cursors.Hand:Cursors.Arrow;
            Canvas.SetLeft(paper,(plane.ActualWidth-w)/2+dx);
            Canvas.SetTop(paper,(plane.ActualHeight-h)/2+dy);
            RenderOptions.SetBitmapScalingMode(image,zoom>ActualScale()*1.2?BitmapScalingMode.NearestNeighbor:BitmapScalingMode.HighQuality);
            B("Actual").Content=(100*zoom/ActualScale()).ToString("0.#")+"%";
        }
        void Zoom(double z,Point? at=null) {
            if(image.Source==null)return;
            fit=false;
            z=Math.Max(.01,Math.Min(Math.Min(64*ActualScale(),64000/Math.Max(Width,Height)),z));
            double x=(at?.X??plane.ActualWidth/2)-plane.ActualWidth/2;
            double y=(at?.Y??plane.ActualHeight/2)-plane.ActualHeight/2;
            dx=x+(dx-x)*z/zoom;dy=y+(dy-y)*z/zoom;zoom=z;Layout();
        }
        void Rotate() {
            if(image.Source==null)return;
            angle=(angle+90)%360;image.LayoutTransform=new RotateTransform(angle);Fit();Info();
        }
        void Background() {
            background=(background+1)%3;
            paper.Background=background==0?Brush("Checkers"):background==1?Brushes.White:Brushes.Black;
        }
        void Fullscreen() {
            if(!full && current==null)return;
            if(!full) lastState=Window.WindowState;
            full=!full;
            Window.WindowState=WindowState.Normal;
            Window.WindowStyle=full?WindowStyle.None:WindowStyle.SingleBorderWindow;
            Window.ResizeMode=full?ResizeMode.NoResize:ResizeMode.CanResize;
            Window.WindowState=full?WindowState.Maximized:lastState;
            Visible("Header",!full);Visible("StatusBar",!full);Visible("Controls",!full);
            UpdateStrip();
        }
        async void Export() {
            if(busy || current==null || image.Source==null)return;
            try {
                var item=new Item(current,Path.GetDirectoryName(current));
                var save=new SaveFileDialog { Filter=item.Decode?"PNG|*.png":"ONPX|*.onpx",FileName=item.ResultName,
                    InitialDirectory=item.Folder,AddExtension=true,OverwritePrompt=false,Title="Save a copy (existing names get a number)" };
                if(save.ShowDialog(Window)!=true)return;
                var dest=save.FileName;
                if(!dest.EndsWith("."+item.To,StringComparison.OrdinalIgnoreCase))dest+="."+item.To.ToLowerInvariant();
                Lock(true);Message("Converting "+item.Name+"…");
                bool skip=SkipLarger;
                await Task.Run(()=>Codec.Convert(item,skip,null,dest));
                Message(item.State+"    "+item.Outcome+"    "+item.Hint);
            } catch(Exception e) { Message(e.Message); MessageBox.Show(Window,e.Message,"Conversion failed"); }
            finally { Lock(false); }
        }
        void Keys(object sender,KeyEventArgs e) {
            if(busy) { if(e.Key==Key.Escape) Stop();return; }
            if((Keyboard.Modifiers&ModifierKeys.Control)!=0) {
                if(e.Key==Key.O){if((Keyboard.Modifiers&ModifierKeys.Shift)!=0)PickFolder();else PickFiles();}
                else if(e.Key==Key.S && !batch) Export();
                else if(e.Key==Key.C && !batch && image.Source is BitmapSource src) {
                    try { Clipboard.SetImage(src); Message("Copied the decoded image."); } catch(Exception ex){Message(ex.Message);}
                } else return;
            } else if(batch) {
                if(e.Key==Key.Delete) Remove();
                else if(e.Key==Key.Enter && queue.IsKeyboardFocusWithin) OpenSelected();
                else return;
            } else {
                switch(e.Key) {
                    case Key.Left:case Key.PageUp:Move(-1);break;
                    case Key.Right:case Key.PageDown:Move(1);break;
                    case Key.Home:index=0;Move(0);break;
                    case Key.End:index=photos.Count-1;Move(0);break;
                    case Key.Add:case Key.OemPlus:Zoom(zoom*1.25);break;
                    case Key.Subtract:case Key.OemMinus:Zoom(zoom/1.25);break;
                    case Key.D0:Fit();break;
                    case Key.D1:Zoom(ActualScale());break;
                    case Key.R:Rotate();break;
                    case Key.B:Background();break;
                    case Key.G:ToggleStrip();break;
                    case Key.F11:Fullscreen();break;
                    case Key.Escape:if(full)Fullscreen();break;
                    default:return;
                }
            }
            e.Handled=true;
        }
    }
}
