// SPDX-License-Identifier: BSD-3-Clause
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Onpx {
    internal partial class Host {
        internal List<Item> all=new List<Item>(),shown=new List<Item>();
        List<string> roots=new List<string>();
        HashSet<string> removed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DataGrid queue;
        ProgressBar progress;
        CancellationTokenSource work;
        string custom;
        bool scanning;
        bool SkipLarger => Get<CheckBox>("SkipLarger").IsChecked==true;
        static bool Pending(Item item) => item.Output==null && item.State!="Skipped";
        void InitBatch() {
            queue=Get<DataGrid>("Queue"); progress=Get<ProgressBar>("Progress");
            Get<CheckBox>("SkipLarger").Unchecked+=delegate {
                foreach(var it in all.Where(x=>x.State=="Skipped")) {
                    it.State="Ready"; it.Detail=null; it.Outcome="\u2014";
                }
                Refresh();
            };
            Click("AddCurrent",async ()=>{if(current!=null)await Add(new[]{current});});
            Click("Remove",Remove);
            Click("Clear",()=>{
                all.Clear();roots.Clear();removed.Clear();Refresh();Message("Queue cleared. Files are unchanged.");
            });
            Click("Browse",async ()=>{
                string folder=Folder("Choose an output folder. Source subfolders will be preserved.");
                if(folder!=null){custom=folder;await Reload();}
            });
            Click("Reset",async ()=>{custom=null;await Reload();});
            Click("Run",async ()=>{if(busy)Stop();else await Start();});
            Click("Output",()=>{
                var chosen=queue.SelectedItem as Item;
                var last=chosen?.Output??shown.LastOrDefault(x=>x.Output!=null)?.Output;
                if(last!=null)Reveal(Path.GetDirectoryName(last));
            });
            Get<CheckBox>("Recurse").Click+=async delegate { await Reload(); };
            foreach(string id in new[]{"Encode","Decode","Smart"})
                Get<RadioButton>(id).Checked+=delegate {if(!busy)Refresh();};
            queue.SelectionChanged+=delegate {Selection();};
            queue.MouseDoubleClick+=(o,e)=>{
                if(e.OriginalSource is DependencyObject target && ItemsControl.ContainerFromElement(queue,target) is DataGridRow)
                    OpenSelected();
            };
        }
        async void OpenSelected() {
            if(!busy && queue.SelectedItem is Item it) await Accept(new[]{it.Output??it.Source},false);
        }
        void Selection() {
            B("Remove").IsEnabled=!busy && queue.SelectedItems.Count>0;
            string text=queue.SelectedItem is Item it? it.Hint:"Select a file to see its path. Double-click to view it.";
            T("Detail").Text=text;T("Detail").ToolTip=text;
        }
        void Remove() {
            foreach(var it in queue.SelectedItems.Cast<Item>().ToList()) {removed.Add(it.Source);all.Remove(it);}
            Refresh();
        }
        void Lock(bool value) {
            busy=value;
            foreach(var id in new[]{"ViewerTab","ConvertTab","Choose","ChooseDir","OpenFiles","OpenFolder","Settings","AddCurrent","Clear","Remove","Controls","Help"})
                E(id).IsEnabled=!value;
            if(!value && batch) Refresh();
        }
        void Stop() {
            if(work==null)return;
            work.Cancel();
            B("Run").Content=scanning?"Stopping…":"Stopping after this file…";
            B("Run").IsEnabled=false;
        }
        void Refresh() {
            bool encode=Get<RadioButton>("Encode").IsChecked==true;
            bool decode=Get<RadioButton>("Decode").IsChecked==true;
            shown=all.Where(x=>!(x.Decode && encode || !x.Decode && decode)).ToList();
            queue.ItemsSource=shown;
            T("QueueHeading").Text="Queue   "+shown.Count;
            T("NoItemsLabel").Text=all.Count==0?"Images become ONPX. ONPX files become PNG.":"No files match this direction.";
            Visible("NoItems",shown.Count==0);
            B("AddCurrent").IsEnabled=!busy && current!=null;
            B("Clear").IsEnabled=!busy && roots.Count>0;
            T("Dest").Text=custom??"Same folder as each original";
            T("Dest").ToolTip=T("Dest").Text;
            B("Reset").IsEnabled=custom!=null;
            int pending=shown.Count(Pending);
            B("Run").IsEnabled=pending>0;
            B("Run").Content=pending==0?(shown.Count==0?"Convert":"Queue complete"):
                (shown.Any(x=>x.State=="Failed")?"Retry ":"Convert ")+pending+(pending==1?" file":" files");
            B("Output").IsEnabled=shown.Any(x=>x.Output!=null);
            progress.Maximum=Math.Max(1,shown.Count);
            progress.Value=shown.Count-pending;
            Selection();
        }
        async Task Add(string[] files) {
            foreach(string p in files) {
                if(!roots.Contains(p,StringComparer.OrdinalIgnoreCase))roots.Add(p);
                removed.Remove(p);
            }
            await Reload();
        }
        async Task Reload() {
            if(busy)return;
            bool recursive=Get<CheckBox>("Recurse").IsChecked==true;
            Lock(true);scanning=true;
            work=new CancellationTokenSource();
            B("Run").Content="Stop scan";B("Run").IsEnabled=true;
            progress.IsIndeterminate=true;Message("Looking for images…");
            try {
                var scan=await Task.Run(()=>new Scan(roots,recursive,custom,work.Token));
                var old=all.Where(it=>it.Output!=null && File.Exists(it.Output)).ToDictionary(x=>x.Source,StringComparer.OrdinalIgnoreCase);
                var outputs=new HashSet<string>(old.Values.Select(it=>it.Output),StringComparer.OrdinalIgnoreCase);
                var skipped=all.Where(it=>it.State=="Skipped").ToDictionary(x=>x.Source,StringComparer.OrdinalIgnoreCase);
                all=scan.Items.Where(x=>!removed.Contains(x.Source) && !outputs.Contains(x.Source))
                    .Select(x=>old.TryGetValue(x.Source,out var done)?done:skipped.TryGetValue(x.Source,out var prior)?prior:x).ToList();
                Message(all.Count+" supported files"+(scan.Skipped>0?"   ·   "+scan.Skipped+" skipped":"")+". Originals stay in place.");
            } catch(OperationCanceledException){Message("Scan stopped.");}
            catch(Exception e){Message(e.Message);}
            finally {work.Dispose(); work=null;scanning=false;progress.IsIndeterminate=false;Lock(false);}
        }
        public async Task Start() {
            if(busy)return;
            var jobs=shown.Where(Pending).ToList();
            if(jobs.Count==0)return;
            work=new CancellationTokenSource();Lock(true);
            B("Run").Content="Stop after current file";
            B("Run").IsEnabled=true;
            bool skip=SkipLarger;
            int failed=0,ok=0,larger=0,skipped=0;
            try {
                foreach(var item in jobs) {
                    if(work.IsCancellationRequested)break;
                    item.State="Working";queue.Items.Refresh();queue.ScrollIntoView(item);
                    Message((ok+failed+skipped+1)+" / "+jobs.Count+"    "+item.Name);
                    try {
                        await Task.Run(()=>Codec.Convert(item,skip,custom));
                        if(item.State=="Skipped")skipped++; else ok++;
                        if(item.State=="Larger")larger++;
                    } catch(Exception e){item.State="Failed";item.Detail=e.Message;failed++;}
                    queue.Items.Refresh();progress.Value=shown.Count-jobs.Count+ok+failed+skipped;
                    B("Output").IsEnabled=shown.Any(x=>x.Output!=null);
                    Selection();
                }
                Message((work.IsCancellationRequested?"Stopped.  ":"")+ok+" completed   ·   "+failed+" failed   ·   "+skipped+" skipped   \u00b7   "+larger+" larger saved"+(failed>0?"   ·   Select a failed file for details.":""));
            } finally {work.Dispose();work=null;Lock(false);}
        }
    }
}
