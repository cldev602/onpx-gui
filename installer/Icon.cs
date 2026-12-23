// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class IconBuilder {
    static void Main(string[] args) {
        int[] sizes={16,24,32,48,64,128,256};
        using(var dest=new BinaryWriter(File.Create(args[0]))) {
            dest.Write((short)0);dest.Write((short)1);dest.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            foreach(int n in sizes) {
                using(var img=new Bitmap(n,n))
                using(var g=Graphics.FromImage(img))
                using(var bg=new SolidBrush(Color.FromArgb(27,36,38)))
                using(var fg=new SolidBrush(Color.FromArgb(157,234,188)))
                using(var path=new GraphicsPath())
                using(var blob=new MemoryStream()) {
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.ScaleTransform(n/64f,n/64f);
                    path.AddArc(1,1,26,26,180,90);path.AddArc(37,1,26,26,270,90);
                    path.AddArc(37,37,26,26,0,90);path.AddArc(1,37,26,26,90,90);path.CloseFigure();
                    g.FillPath(bg,path);
                    g.FillPolygon(fg,new[]{new Point(9,23),new Point(32,11),new Point(55,23),new Point(32,35)});
                    g.FillPolygon(fg,new[]{new Point(9,31),new Point(32,43),new Point(55,31),new Point(55,41),new Point(32,53),new Point(9,41)});
                    img.Save(blob,ImageFormat.Png);
                    dest.Write((byte)n);dest.Write((byte)n);dest.Write((short)0);dest.Write((short)1);dest.Write((short)32);
                    dest.Write((int)blob.Length);dest.Write(offset);
                    var pos=dest.BaseStream.Position;
                    dest.BaseStream.Position=offset;dest.Write(blob.ToArray());dest.BaseStream.Position=pos;
                    offset+=(int)blob.Length;
                }
            }
        }
    }
}
