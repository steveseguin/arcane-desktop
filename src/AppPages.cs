using System;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // Keep the title, Back and the current actions reachable above long lists.
        sealed class AppPages
        {
            internal readonly Window Dialog;
            internal readonly StackPanel Actions=new StackPanel {Orientation=Orientation.Horizontal};
            internal readonly ScrollViewer Body=new ScrollViewer {VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            readonly TextBlock heading=new TextBlock {FontSize=22,FontWeight=FontWeights.SemiBold,
                VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            readonly Button back;
            readonly ContentControl strip=new ContentControl {HorizontalContentAlignment=HorizontalAlignment.Stretch};
            internal readonly ContentControl Footer=new ContentControl {HorizontalContentAlignment=HorizontalAlignment.Stretch};
            readonly DockPanel root=new DockPanel();
            internal readonly CancellationToken Closed;
            internal Func<bool> HasDraft;
            internal bool Sending;
            internal Action Interrupt;
            internal Action PageLeaving;
            internal Action OnAway;
            internal Func<bool> LeaveAgents;
            Action previous;
            internal bool Busy { get => !root.IsEnabled; set => root.IsEnabled=!value; }

            internal AppPages(ChatWindow chat) {
                Dialog=chat.AppWindow("Apps");
                Dialog.MinHeight=Math.Min(Dialog.MaxHeight,370);
                root.Background=Dialog.Background;
                var lifetime=new CancellationTokenSource();
                Closed=lifetime.Token;
                void Away() => OnAway?.Invoke();
                Dialog.SourceInitialized+=(_,e)=>chat.SessionAway+=Away;
                Dialog.Closed+=(_,e)=>{ chat.SessionAway-=Away; LeavePage(); lifetime.Cancel(); lifetime.Dispose(); };
                Dialog.Closing+=(_,e)=>e.Cancel=Sending || !Leave() || LeaveAgents?.Invoke()==false;
                Dialog.Content=root;
                var top=new DockPanel {Margin=new Thickness(20,16,20,6)};
                DockPanel.SetDock(top,Dock.Top);
                DockPanel.SetDock(strip,Dock.Top);
                DockPanel.SetDock(Footer,Dock.Bottom);
                root.Children.Add(top);
                root.Children.Add(strip);
                root.Children.Add(Footer);
                root.Children.Add(Body);
                DockPanel.SetDock(Actions,Dock.Right);
                top.Children.Add(Actions);
                back=new Button {Name="AppsBack",ToolTip="Back (Esc)",Style=(Style)chat.Window.FindResource(typeof(Button)),
                    Padding=new Thickness(7,9,10,9),Margin=new Thickness(-5,0,4,0),
                    Content=new TextBlock {Text="\uE72B",Style=(Style)chat.Window.FindResource("Glyph")}};
                AutomationProperties.SetName(back,"Back");
                back.Click+=(_,e)=>{ if (Leave()) previous?.Invoke(); };
                top.Children.Add(back);
                top.Children.Add(heading);
                Dialog.KeyDown+=(_,e)=>{
                    if (e.Key!=Key.Escape || Busy || e.IsRepeat) return;
                    e.Handled=true;
                    if (Interrupt!=null) { Interrupt(); return; }
                    if (previous==null) Dialog.Close(); else if (Leave()) previous();
                };
            }

            internal bool Leave() => !Dialog.IsLoaded || HasDraft?.Invoke()!=true ||
                MessageBox.Show(Dialog,"Discard your unsent text?","Leave this screen",
                    MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;

            void LeavePage() {
                var leave=PageLeaving;
                PageLeaving=null;
                OnAway=null;
                leave?.Invoke();
            }

            internal void Show(string title,StackPanel page,Action goBack=null,FrameworkElement tabs=null) {
                LeavePage();
                previous=goBack;
                HasDraft=null;
                Interrupt=null;
                Footer.Content=null;
                back.Visibility=goBack==null ? Visibility.Collapsed : Visibility.Visible;
                heading.Text=Dialog.Title=title;
                heading.ToolTip=title;
                Actions.Children.Clear();
                strip.Content=tabs;
                page.Margin=new Thickness(24,3,24,20);
                Body.Content=page;
                Body.ScrollToTop();
            }
        }

        TextBox AppResult(string text) => new TextBox {
            Text=text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,BorderThickness=new Thickness(3,0,0,0),
            Background=Brush("Pale"),BorderBrush=Brush("Line"),Foreground=Brush("Ink"),
            Padding=new Thickness(8,7,8,7),MaxHeight=116,VerticalScrollBarVisibility=ScrollBarVisibility.Auto
        };

        Button AppEntry(StackPanel panel,string title,string description,string icon,Action action,string state=null)
        {
            var row=new DockPanel();
            var glyph=new TextBlock {Text=icon,Style=(Style)Window.FindResource("Glyph"),Foreground=Brush("Violet"),
                Width=30,FontSize=18};
            row.Children.Add(glyph);
            var chevron=new TextBlock {Text="\uE76C",Style=(Style)Window.FindResource("Glyph"),FontSize=12,
                Foreground=Brush("Muted"),Margin=new Thickness(10,0,0,0)};
            DockPanel.SetDock(chevron,Dock.Right);
            row.Children.Add(chevron);
            if (state!=null) {
                var status=new TextBlock {Text=state,Foreground=Brush(state=="On" ? "Violet" : "Muted"),
                    VerticalAlignment=VerticalAlignment.Center,FontSize=13,Margin=new Thickness(8,0,0,0)};
                DockPanel.SetDock(status,Dock.Right);
                row.Children.Add(status);
            }
            var text=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            text.Children.Add(new TextBlock {Text=title,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
            if (description!=null) text.Children.Add(new TextBlock {Text=description,TextWrapping=TextWrapping.Wrap,
                Foreground=Brush("Muted"),FontSize=13,Margin=new Thickness(0,2,0,0)});
            row.Children.Add(text);
            var button=AppAction(panel,title,action);
            button.Style=(Style)Window.FindResource("Tile");
            button.Content=row;
            button.Padding=new Thickness(13,11,13,11);
            button.Margin=new Thickness(0,4,0,4);
            AutomationProperties.SetName(button,title+(state==null ? "" : ", "+state));
            if (description!=null) AutomationProperties.SetHelpText(button,description);
            return button;
        }
    }
}
