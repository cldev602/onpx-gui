// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Onpx {
    // Display orientation only. Save and convert always go through the unmodified source.
    internal static class Orientation {
        static uint Big(byte[] b,int n) =>
            (uint)(b[n]<<24 | b[n+1]<<16 | b[n+2]<<8 | b[n+3]);
        public static int FromPng(Stream s) {
            using(var r=new BinaryReader(s,System.Text.Encoding.ASCII,true)) {
                if(s.Length<8 || r.ReadUInt64()!=0x0a1a0a0d474e5089UL)return 1;
                while(s.Length-s.Position>=12) {
                    uint size=Big(r.ReadBytes(4),0),tag=r.ReadUInt32();
                    if(size>s.Length-s.Position-4 || tag==0x444e4549) break;
                    if(tag==0x66495865 && size<=16777216)return FromExif(r.ReadBytes((int)size));
                    s.Position+=size+4L;
                }
            }
            return 1;
        }
        public static int FromExif(byte[] b) {
            if(b.Length<10)return 1;
            bool little=b[0]==73 && b[1]==73;
            if(!little && !(b[0]==77 && b[1]==77))return 1;
            int Word(int n)=>little?b[n]+256*b[n+1]:256*b[n]+b[n+1];
            uint Long(int n)=>little?(uint)(Word(n)|(Word(n+2)<<16)):Big(b,n);
            if(Word(2)!=42 || Long(4)>b.Length-2)return 1;
            int p=(int)Long(4), count=Word(p);
            p+=2;
            for(int i=0;i<count && p<=b.Length-12;i++,p+=12)
                if(Word(p)==274 && Word(p+2)==3 && Long(p+4)==1)return Word(p+8);
            return 1;
        }
        public static BitmapSource Apply(BitmapSource src,int n) {
            if(n<2 || n>8)return src;
            var matrix=Matrix.Identity;
            if(n==2 || n==4 || n==5 || n==7) matrix.Scale(-1,1);
            matrix.Rotate(n==3 || n==4?180:n==5 || n==8?270:n==6 || n==7?90:0);
            var result=new TransformedBitmap(src,new MatrixTransform(matrix));
            result.Freeze();
            return result;
        }
    }

    internal partial class Host {
        bool gallery;
        CancellationTokenSource thumbsRequest;
        readonly Dictionary<string,BitmapSource> cached=new Dictionary<string,BitmapSource>(StringComparer.OrdinalIgnoreCase);
        void ToggleStrip() { if(current!=null){gallery=!gallery;UpdateStrip();} }
        static BitmapSource Thumbnail(string file,CancellationToken token) {
            var pic=Codec.Preview(file,token);
            token.ThrowIfCancellationRequested();
            double scale=Math.Min(1,192d/Math.Max(pic.PixelWidth,pic.PixelHeight));
            var scaled=new TransformedBitmap(pic,new ScaleTransform(scale,scale));
            // Cache only a detached miniature, never a chain that retains the full raster.
            var result=new WriteableBitmap(scaled);
            result.Freeze();
            return result;
        }
        async void UpdateStrip() {
            thumbsRequest?.Cancel();
            bool visible=gallery && current!=null && !batch && !full;
            Visible("Strip",visible);
            var strip=Get<StackPanel>("Thumbs");
            strip.Children.Clear();
            if(!visible)return;
            var request=thumbsRequest=new CancellationTokenSource();
            try {
                var local=photos;
                int first=Math.Max(0,Math.Min(local.Count-7,index-3));
                var slots=new List<(Image image,string file)>();
                for(int i=first;i<Math.Min(first+7,local.Count);i++) {
                    int target=i;
                    var previewImage=new Image{Stretch=Stretch.Uniform};
                    var slot=new Button{Width=102,Height=68,Padding=new Thickness(3),
                        Background=i==index?Brush("Mint"):new SolidColorBrush(Color.FromRgb(43,47,53)),
                        ToolTip=Path.GetFileName(local[i]),Content=new Border{Child=previewImage,Width=96,Height=62,Background=Brushes.Black}};
                    slot.Click+=async delegate {if(!busy){index=target;await Show();}};
                    strip.Children.Add(slot);
                    slots.Add((previewImage,local[i]));
                }
                foreach(var entry in slots) {
                    request.Token.ThrowIfCancellationRequested();
                    try {
                        string key=entry.file+"|"+File.GetLastWriteTimeUtc(entry.file).Ticks;
                        if(!cached.TryGetValue(key,out var bmp)) {
                            bmp=await Task.Run(()=>Thumbnail(entry.file,request.Token));
                            request.Token.ThrowIfCancellationRequested();
                            if(cached.Count>=35)cached.Clear();
                            cached[key]=bmp;
                        }
                        entry.image.Source=bmp;
                    } catch(Exception e) when(!(e is OperationCanceledException)) {entry.image.ToolTip=e.Message;}
                }
            } catch(OperationCanceledException){}
            finally { if(thumbsRequest==request)thumbsRequest=null;request.Dispose(); }
        }
    }
}
