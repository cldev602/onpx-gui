// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Onpx {
    internal sealed class Item {
        public string Source, Root, RelativeDir, Output;
        public string Name => Path.GetFileName(Source);
        public string Folder => Path.GetDirectoryName(Source);
        public bool Decode => Path.GetExtension(Source).Equals(".onpx", StringComparison.OrdinalIgnoreCase);
        public string To => Decode ? "PNG" : "ONPX";
        public string From => Path.GetExtension(Source).TrimStart('.').ToUpperInvariant();
        public string InputSize {get;set;}
        public string State {get;set;} = "Ready";
        public string Outcome {get;set;} = "—";
        public string Detail {get;set;}
        public string Hint => Detail ?? Source;
        public string ResultName => Path.GetFileNameWithoutExtension(Source) + (Decode ? ".png" : ".onpx");
        public string Destination(string custom) => custom==null ? Folder : Path.Combine(custom,RelativeDir);
        public Item(string file, string root) {
            Source=file; Root=root; RelativeDir=Folder.Substring(root.Length).TrimStart('\\');
            InputSize=Codec.Size(new FileInfo(file).Length);
        }
    }

    internal sealed class Scan {
        public const string LegacyFolder="ONPX Output";
        public static readonly string[] Kinds={".onpx",".png",".jpeg",".jpg",".webp",".avif"};
        public static bool Supports(string file) => Kinds.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);
        internal readonly List<Item> Items=new List<Item>();
        internal int Skipped;
        readonly HashSet<string> seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly bool deep;
        readonly string excluded;
        readonly CancellationToken token;

        public Scan(IEnumerable<string> inputs, bool recursive, string custom, CancellationToken ct) {
            token=ct; deep=recursive; excluded=custom?.TrimEnd('\\');
            foreach(string input in inputs) {
                token.ThrowIfCancellationRequested();
                try {
                    string p=Path.GetFullPath(input);
                    if(Directory.Exists(p)) {
                        if(p.Length>Path.GetPathRoot(p).Length) p=p.TrimEnd('\\');
                        Visit(p,p);
                    } else if(File.Exists(p) && Supports(p)) Add(p,Path.GetDirectoryName(p));
                    else Skipped++;
                } catch(Exception e) when (PathError(e)) { Skipped++; }
            }
        }
        static bool PathError(Exception e) => e is IOException || e is UnauthorizedAccessException ||
            e is ArgumentException || e is NotSupportedException || e is System.Security.SecurityException;
        void Add(string p, string root) {
            if(seen.Add(p)) Items.Add(new Item(p,root));
        }
        void Visit(string dir,string root) {
            try {
                foreach(var p in Directory.EnumerateFileSystemEntries(dir).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)) {
                    token.ThrowIfCancellationRequested();
                    try {
                        var attrs=File.GetAttributes(p);
                        if((attrs & FileAttributes.ReparsePoint)!=0) { Skipped++; continue; }
                        if((attrs & FileAttributes.Directory)!=0) {
                            // Never walk into previous output or a directory junction.
                            if(!deep || String.Equals(Path.GetFileName(p),LegacyFolder,StringComparison.OrdinalIgnoreCase)
                                || String.Equals(p,excluded,StringComparison.OrdinalIgnoreCase)) continue;
                            Visit(p,root);
                        } else if(Supports(p)) Add(p,root);
                    } catch(Exception e) when(PathError(e)) { Skipped++; }
                }
            } catch(Exception e) when(PathError(e)) { Skipped++; }
        }
    }

    internal static class Codec {
        static readonly string Bin=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine");
        public static string Size(long n) => n < 1024 ? n+" B" :
            n < 1048576 ? (n/1024d).ToString("0.#")+" KiB" : (n/1048576d).ToString("0.##")+" MiB";

        static readonly HashSet<string> checkedTools=new HashSet<string>();
        static string Tool(string name) {
            string path=Path.Combine(Bin,name);
            lock(checkedTools) {
                if(!checkedTools.Contains(name)) {
                    using(var file=File.OpenRead(path))
                    using(var sha=SHA256.Create()) {
                        var digest=BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
                        if(!String.Equals(Pins.Digests[name],digest,StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Unexpected codec version. Reinstall ONPX.");
                    }
                    checkedTools.Add(name);
                }
            }
            return path;
        }

        // Windows file names cannot contain quotes. No shell is involved.
        static string Quote(string s) {
            if(s.Contains("\"") || s.EndsWith("\\")) throw new IOException("Invalid input path.");
            return "\""+s+"\"";
        }
        static MemoryStream Run(string tool, string args, out string note, CancellationToken cancel) {
            cancel.ThrowIfCancellationRequested();
            var start=new ProcessStartInfo(Tool(tool),args) {
                WorkingDirectory=Bin,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardError=true,RedirectStandardOutput=true,StandardErrorEncoding=System.Text.Encoding.UTF8
            };
            start.EnvironmentVariables["PATH"]=Environment.SystemDirectory;
            var buffer=new MemoryStream();
            using(var proc=Process.Start(start))
            using(cancel.Register(()=>{try { if(!proc.HasExited) proc.Kill(); } catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){} })) {
                var errors=proc.StandardError.ReadToEndAsync();
                var copy=proc.StandardOutput.BaseStream.CopyToAsync(buffer);
                if(!proc.WaitForExit(1800000)) { proc.Kill(); throw new IOException("Codec timeout."); }
                copy.GetAwaiter().GetResult();
                note=errors.GetAwaiter().GetResult().Trim();
                cancel.ThrowIfCancellationRequested();
                if(proc.ExitCode!=0) {
                    buffer.Dispose();
                    throw new InvalidDataException(note.Length==0 ? "Could not process this image." : note);
                }
            }
            buffer.Position=0;
            return buffer;
        }
        public static BitmapSource Preview(string file,CancellationToken ct) {
            string ext=Path.GetExtension(file).ToLowerInvariant();
            if(ext!=".onpx" && ext!=".png") {
                using(var bytes=Run("onpx-import.exe",Quote(file),out _,ct))
                using(var reader=new BinaryReader(bytes)) {
                    int w=reader.ReadInt32(),h=reader.ReadInt32(),channels=reader.ReadInt32(),bits=reader.ReadInt32();
                    int icc=reader.ReadInt32(),exif=reader.ReadInt32();
                    if(w<1 || h<1 || w>8192 || h>8192 || w*h>16777216 || (bits!=8 && bits!=16) || (channels!=3 && channels!=4))
                        throw new InvalidDataException("Invalid image header.");
                    int stride=w*channels*(bits/8);
                    var pixels=reader.ReadBytes(h*stride);
                    if(pixels.Length!=h*stride) throw new InvalidDataException("Truncated image.");
                    var fmt=bits==16 ? (channels==4?PixelFormats.Rgba64:PixelFormats.Rgb48) :
                        (channels==4?PixelFormats.Bgra32:PixelFormats.Rgb24);
                    if(channels==4 && bits==8)
                        for(int i=0;i<pixels.Length;i+=4) (pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);
                    var source=BitmapSource.Create(w,h,96,96,fmt,null,pixels,stride);
                    source.Freeze();
                    if(icc<0 || exif<0 || (long)icc+exif>16777216 || bytes.Length-bytes.Position!=(long)icc+exif)
                        throw new InvalidDataException("Invalid image metadata.");
                    bytes.Position+=icc;
                    return Orientation.Apply(source,Orientation.FromExif(reader.ReadBytes(exif)));
                }
            }
            using(Stream s=ext==".onpx" ? (Stream)Run("onpx.exe","preview "+Quote(file),out _,ct) : File.OpenRead(file)) {
                var orientation=Orientation.FromPng(s);
                s.Position=0;
                var raw=BitmapFrame.Create(s,BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
                if(raw.PixelWidth>8192 || raw.PixelHeight>8192 || (long)raw.PixelWidth*raw.PixelHeight>16777216)
                    throw new InvalidDataException("Image exceeds ONPX size limits.");
                ct.ThrowIfCancellationRequested();
                var pic=new WriteableBitmap(raw);
                pic.Freeze();
                return Orientation.Apply(pic,orientation);
            }
        }

        static string Publish(string tmp,string destination) {
            // Create-new semantics even when two conversions finish at the same time.
            string path=destination;
            for(int i=2; ;i++) {
                try { File.Move(tmp,path); return path; }
                catch(IOException) when(i<10000 && (File.Exists(path) || Directory.Exists(path))) {
                    path=Path.Combine(Path.GetDirectoryName(destination),Path.GetFileNameWithoutExtension(destination)+" ("+i+")"+Path.GetExtension(destination));
                }
            }
        }
        public static void Convert(Item item, bool skipLarger, string custom=null, string exact=null) {
            string dir=exact==null?item.Destination(custom):Path.GetDirectoryName(exact);
            string final=exact??Path.Combine(dir,item.ResultName);
            // Refuse to follow output junctions into unrelated folders.
            for(var d=new DirectoryInfo(dir);d!=null;d=d.Parent)
                if(d.Exists && (d.Attributes & FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Choose an output path without linked folders.");
            Directory.CreateDirectory(dir);
            string tmp=Path.Combine(dir,".onpx-"+Guid.NewGuid().ToString("N")+(item.Decode?".png":".tmp"));
            try {
                long before=new FileInfo(item.Source).Length;
                string args=Quote(item.Source)+" "+Quote(tmp);
                if(!item.Decode) {
                    if(Path.GetExtension(item.Source).ToLowerInvariant()!=".png") Tool("onpx-import.exe");
                    if(!File.Exists(Path.Combine(Environment.SystemDirectory,"nvcuda.dll")))
                        throw new IOException("Standard encoding requires a compatible NVIDIA GPU and driver. PNG export is still available.");
                    Tool("onpx-fit.exe"); Tool("cublas64_13.dll"); Tool("cublasLt64_13.dll");
                }
                // Do not interrupt a GPU worker mid-file. Cancellation stops the next item.
                string command=item.Decode?"decode "+args:"encode "+args+" --standard"+(skipLarger?" --skip-larger":"");
                using(var result=Run("onpx.exe",command,out string note,CancellationToken.None)) {
                    if(item.Decode) using(Run("onpx.exe","verify "+args,out _,CancellationToken.None)) {}
                    if(!item.Decode && skipLarger && !File.Exists(tmp)) {
                        // The pinned encoder verifies in memory and reports the skipped size without writing a file.
                        using(var reader=new StreamReader(result)) {
                            var match=System.Text.RegularExpressions.Regex.Match(reader.ReadToEnd(),@"Skipped larger ONPX file \((\d+) bytes\)");
                            if(!match.Success || !long.TryParse(match.Groups[1].Value,out var bytes) || bytes<=before)
                                throw new InvalidDataException("Encoder returned no file or valid size.");
                            item.State="Skipped";
                            item.Outcome=Size(bytes)+" (larger)";
                            item.Detail="Larger than original. No file saved. Uncheck 'Skip larger ONPX files' in Convert to save it. "+item.Source;
                            return;
                        }
                    }
                    long n=new FileInfo(tmp).Length;
                    item.Output=Publish(tmp,final);
                    item.Detail=(String.IsNullOrWhiteSpace(note)?"":note+Environment.NewLine)+item.Output;
                    item.State=item.Decode?"Restored":n>before?"Larger":"Verified";
                    item.Outcome=Size(n)+(before==0?"":"  "+((n/(double)before-1)*100).ToString("+0.0;-0.0;0.0")+"%");
                }
            } finally { if(File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
