using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        event Action SelectedModelChanged;

        void SharePage(AppPages ui,AgentInbox inbox,Action back) {
            var page=new StackPanel();
            ui.Show("Share this PC’s AI",page,back);
            void Title(string value) => page.Children.Add(new TextBlock {Text=value,TextWrapping=TextWrapping.Wrap,
                FontSize=16,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,10,0,2)});
            var status=AppHint(page,"");
            status.Name="ShareStatus";
            status.Visibility=Visibility.Collapsed;
            void Report(string text) {
                status.Visibility=Visibility.Visible;
                status.Text=text;
            }
            void Observe(ModelHost host) {
                void Update() {
                    if (ui.Closed.IsCancellationRequested || ui.Body.Content!=page || Sharing!=host) return;
                    if (host.Stopped) Report("Sharing stopped.");
                    Render();
                }
                host.Changed+=Update;
                page.Unloaded+=(_,e)=>host.Changed-=Update;
            }
            void Render() {
                page.Children.Clear();
                ui.Actions.Children.Clear();
                page.Children.Add(status);
                var host=Sharing;
                if (host==null || host.Stopped) {
                    bool local=server==null && browserModel!=null && model!=null;
                    Title(local ? browserModel.Name : "Choose a local chat model");
                    if (server!=null || !Preferences.IsEngine(settings.Engine)) {
                        AppHint(page,server!=null ? "Disconnect from the remote server and load a model on this PC first." :
                            "Set up the Arcane engine in Model library first.");
                        return;
                    }
                    AppAction(ui.Actions,local ? "Change model":"Choose model",async ()=>{
                        if (Busy) return;
                        var picker=new OpenFileDialog {Title="Choose a local chat model",Filter="GGUF model|*.gguf"};
                        if (picker.ShowDialog(ui.Dialog)!=true) return;
                        ui.Busy=true;
                        try {
                            Report("Loading the model…");
                            await OpenModel(picker.FileName);
                            status.Visibility=Visibility.Collapsed;
                            if (browserModel==null) Report("Couldn’t load this model. Check the model in the library.");
                        } finally { ui.Busy=false; Render(); }
                    }).Name="ShareChoose";
                    AppHint(page,"Approved computers can get automatic text answers and live chat while sharing is on. Your chats, files and apps stay private.");
                    if (!Connections.Installed)
                        AppHint(page,"First use downloads Node.js, Ninja and WebRTC for this account (about 105 MB installed).");
                    AppHint(page,"Uses VDO.Ninja over the internet. Compare codes to approve each PC. Previous approvals resume for this model.");
                    var start=AppAction(page,"Start sharing",async ()=>{
                        if (ui.Busy || Busy || !local) return;
                        var selected=browserModel;
                        var path=model;
                        bool wasConnected=Connections.Running;
                        ui.Busy=true;
                        Report("Starting…");
                        var progress=new Progress<string>(s=>{ if (ui.Busy) Report(s); });
                        try {
                            await Connections.Connect(inbox,null,progress,ui.Closed);
                            ui.Closed.ThrowIfCancellationRequested();
                            var link=Connections.ForSharing();
                            if (link.Saved && !string.Equals(link.SharedModel,path,StringComparison.OrdinalIgnoreCase)) {
                                Report("Access is tied to "+Path.GetFileNameWithoutExtension(link.SharedModel)+
                                    ". Choose that model or forget AI access to share a different one.");
                                Render();
                                return;
                            }
                            if (selected!=browserModel || server!=null || !AppsAllowed) throw new InvalidOperationException();
                            host=Sharing=new ModelHost(this,Connections,selected);
                            await host.Start(path,progress,ui.Closed);
                            if (ui.Closed.IsCancellationRequested || selected!=browserModel) throw new OperationCanceledException();
                            status.Visibility=Visibility.Collapsed;
                            host.Changed+=()=>{ if (host.Stopped && Sharing==host && !closing) Refresh(); };
                            Observe(host);
                            Refresh();
                            Render();
                        } catch (Exception) {
                            host?.Dispose();
                            if (!wasConnected) Connections.Dispose();
                            if (!ui.Closed.IsCancellationRequested) {
                                Report("Couldn’t start sharing. Check your internet connection and local model, then retry.");
                                Render();
                            }
                        } finally { ui.Busy=false; }
                    },true);
                    start.Name="ShareStart";
                    start.IsEnabled=local && inbox!=null;
                    if (Connections.Running && Connections.ForSharing().Saved) {
                        AppAction(page,"Forget AI access…",()=>{
                            if (MessageBox.Show(ui.Dialog,"Remove this PC’s AI permissions and saved AI jobs? Your ordinary pairings will stay.",
                                "Forget AI access",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
                            try { Connections.ForSharing().Forget(); Report("AI access removed."); Render(); }
                            catch (Exception) { Report("Couldn’t remove saved access. Close other Desktop windows and try again."); }
                        }).Name="ShareForget";
                    }
                    return;
                }
                AppAction(ui.Actions,"Stop sharing",()=>host.Dispose()).Name="ShareStop";
                Title(host.Model.Name);
                var state=host.State;
                var peers=(object[])Json.Get(state,"pairs");
                string activity=Json.Flag(state,"busy") ? "Answering" : "Ready";
                int pending=Convert.ToInt32(Json.Get(state,"pending"));
                AppHint(page,activity+"  ·  "+host.Link.Id+(pending==0 ? "" : "  ·  "+pending+(pending==1 ? " open request":" open requests")));
                if (Json.Flag(state,"warning")) AppHint(page,"Delivery is delayed. Keep both computers connected.");
                foreach (var peer in peers) {
                    string pair=Json.Str(peer,"id"),phase=Json.Str(peer,"phase"),code=Json.Str(peer,"code");
                    bool paired=phase=="paired";
                    Title(Json.Str(peer,"peer")+(paired ? (Json.Flag(peer,"online") ? "  ·  Online":"  ·  Offline") : ""));
                    if (phase=="invite") {
                        AppHint(page,"Would like to use this model.");
                        AppAction(page,"Compare codes",()=>host.Send(new {type="compare",pair}),true).Name="ShareCompare";
                    } else if (phase=="compare") {
                        AppHint(page,"Compare all four groups privately. Confirming lets the other PC use this model for text and live chat for 30 days while sharing is on.");
                        page.Children.Add(new TextBlock {Text=code,Name="ShareCode",FontSize=22,Foreground=Brush("Violet"),
                            FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,6,0,10)});
                        AppAction(page,"Codes match",()=>host.Send(new {type="confirm",pair,code}),true).Name="ShareConfirm";
                    } else if (!paired) AppHint(page,"Waiting for confirmation on the other PC.");
                    AppAction(page,paired ? "Remove access" : phase=="invite" ? "Decline" : "Cancel",()=>{
                        if (!paired || MessageBox.Show(ui.Dialog,"Stop this PC’s requests and remove its AI access?",
                            "Remove access",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK)
                            host.Send(new {type="remove",pair});
                    }).Name=paired ? "ShareRemove" : "ShareDecline";
                }
                var invite=new StackPanel();
                if (peers.Length==0) page.Children.Add(invite);
                else page.Children.Add(new Expander {Header="Add another computer",Content=invite,Margin=new Thickness(0,10,0,4)});
                var info=AppHint(invite,"On the other PC, open Apps → Agents → Join with an invite. Already in this room? Invite "+host.Link.Id+" from Paired work.");
                AppAction(invite,"Copy private invite",()=>{
                    info.Text=TryCopyText(() => Sharing==host && !host.Stopped && host.Link.Running ? host.Link.Invite : null)
                        ? "Invite copied. Share it privately. Anyone with it can enter this room." : CopyFailed;
                },true).Name="ShareCopy";
                AppHint(page,"Stop sharing ends automatic replies. To leave the room too, go back and choose Disconnect or quit Desktop.");
            }
            void SelectionChanged() {
                if (!ui.Busy && !ui.Closed.IsCancellationRequested && ui.Body.Content==page && Sharing?.Stopped!=false)
                    Render();
            }
            SelectedModelChanged+=SelectionChanged;
            page.Unloaded+=(_,e)=>SelectedModelChanged-=SelectionChanged;
            if (Sharing?.Stopped==false) Observe(Sharing);
            Render();
        }
    }
}
