using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using ControlRow=ArcaneDesktop.ChatWindow.ControlRow;

namespace ArcaneDesktop
{
    // Chrome starts a separate native host for this one tab. Never open chat,
    // restore a profile, start services, or write ordinary text to stdout here.
    internal sealed class TabInspector : Window
    {
        const string Extension="chrome-extension://iadfobdpocljdeehnnbmcapeakkmkjpf/";
        readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        readonly ObservationSession browser;
        readonly ObservableCollection<ControlRow> rows=new ObservableCollection<ControlRow>();
        readonly TextBlock origin=new TextBlock {Name="TabOrigin",FontWeight=FontWeights.SemiBold,
            FontSize=16,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
        readonly TextBlock status=new TextBlock {Name="TabStatus",TextWrapping=TextWrapping.Wrap};
        readonly ListBox list=new ListBox {Name="TabRows",Margin=new Thickness(0,12,0,0)};
        readonly Button read=Action("TabRead","Read visible controls");
        readonly Button selected=Action("TabSelected","Read selected");
        bool started,loading;

        internal static int Run(string[] args)
        {
            if (args.Length<1 || args.Length>2 || args[0]!=Extension ||
                (args.Length==2 && !Regex.IsMatch(args[1],@"\A--parent-window=[0-9]{1,20}\z"))) return 1;
            try {
                var app=new Application();
                return app.Run(new TabInspector(new TabConnection(Console.OpenStandardInput(),Console.OpenStandardOutput())));
            } catch (Exception) { return 1; }
        }

        static Button Action(string name,string text) => new Button {
            Name=name,Content=text,Padding=new Thickness(12,6,12,6),Margin=new Thickness(0,0,8,8)
        };

        internal TabInspector(TabConnection connection)
        {
            Title="Arcane Desktop · Inspect this tab";
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            Width=540;
            Height=490;
            MinWidth=360;
            MinHeight=320;
            FontSize=14;
            var panel=new DockPanel {Margin=new Thickness(20)};
            Content=panel;
            var top=new StackPanel();
            DockPanel.SetDock(top,Dock.Top);
            panel.Children.Add(top);
            var bar=new DockPanel();
            var stop=Action("TabStop","Stop");
            stop.HorizontalAlignment=HorizontalAlignment.Right;
            bar.Children.Add(new TextBlock {Text="Read-only tab",FontSize=21,FontWeight=FontWeights.SemiBold});
            bar.Children.Add(stop);
            top.Children.Add(bar);
            top.Children.Add(origin);
            top.Children.Add(new TextBlock {TextWrapping=TextWrapping.Wrap,
                Text="Check the site before reading. Visible labels can include personal information. This window keeps them on this PC. Stop closes the inspector and leaves the tab open."});
            var actions=new WrapPanel {Margin=new Thickness(0,14,0,0)};
            top.Children.Add(actions);
            actions.Children.Add(read);
            actions.Children.Add(selected);
            top.Children.Add(status);
            panel.Children.Add(list);
            list.ItemsSource=rows;
            AutomationProperties.SetName(list,"Tab controls");
            list.IsEnabled=read.IsEnabled=selected.IsEnabled=false;
            status.Text="Waiting for the selected site…";
            browser=new ObservationSession("browser",connection.ExchangeAsync,connection.CloseAsync);
            connection.Disconnected+=()=>Dispatcher.InvokeAsync(End);
            Closed+=(_,e)=>{
                lifetime.Cancel();
                _=browser.CloseAsync();
                rows.Clear();
                origin.Text=status.Text="";
                lifetime.Dispose();
            };
            bool offered=false;
            Loaded+=async (_,e)=>{
                if (offered || lifetime.IsCancellationRequested) return;
                offered=true;
                try {
                    string site=await connection.OfferAsync(lifetime.Token);
                    if (lifetime.IsCancellationRequested) return;
                    origin.Text=site;
                    status.Text="Waiting for your approval. No labels have been requested.";
                    read.IsEnabled=true;
                } catch (Exception) { End(); }
            };
            stop.Click+=(_,e)=>End();
            PreviewKeyDown+=(_,e)=>{ if (e.Key==Key.Escape) { e.Handled=true; End(); } };
            list.SelectionChanged+=(_,e)=>selected.IsEnabled=!loading && list.SelectedIndex>=0;
            read.Click+=async (_,e)=>{ if (read.IsEnabled) await Observe(null); };
            selected.Click+=async (_,e)=>{
                if (selected.IsEnabled && list.SelectedItem is ControlRow item) await Observe(item);
            };
        }

        void End() { if (!lifetime.IsCancellationRequested) Close(); }

        void Publish(IReadOnlyList<ObservedControl> scene)
        {
            // Always observe the complete scene. Avoid invalidating every WPF
            // container and accessibility peer when only a few labels changed.
            list.SelectedIndex=-1;
            if (rows.Count==scene.Count) {
                const int limit=16;
                var changes=new List<int>();
                for (int i=0;i<scene.Count && changes.Count<=limit;i++)
                    if (!scene[i].SameObservation(rows[i].Node)) changes.Add(i);
                if (changes.Count<=limit) {
                    foreach (int index in changes) rows[index]=new ControlRow(scene[index]);
                    return;
                }
            }
            rows.Clear();
            foreach (var node in scene) rows.Add(new ControlRow(node));
        }

        async Task Observe(ControlRow item)
        {
            if (lifetime.IsCancellationRequested || loading) return;
            var token=lifetime.Token;
            var timer=Stopwatch.StartNew();
            loading=true;
            read.IsEnabled=selected.IsEnabled=list.IsEnabled=false;
            status.Text="Reading…";
            try {
                if (!started) {
                    await browser.StartAsync(token);
                    token.ThrowIfCancellationRequested();
                    started=true;
                }
                if (item==null) {
                    var scene=await browser.SceneAsync(token);
                    token.ThrowIfCancellationRequested();
                    Publish(scene);
                } else {
                    int index=rows.IndexOf(item);
                    var fresh=await browser.ReadAsync(item.Id,token);
                    token.ThrowIfCancellationRequested();
                    rows[index]=new ControlRow(fresh);
                    list.SelectedIndex=index;
                }
                status.Text=(item==null ? rows.Count+" controls" : "Selected item refreshed")+
                    " · "+timer.Elapsed.TotalMilliseconds.ToString("0.#")+" ms";
                loading=false;
                list.IsEnabled=read.IsEnabled=true;
                selected.IsEnabled=list.SelectedIndex>=0;
            } catch (Exception) { End(); }
        }
    }
}
