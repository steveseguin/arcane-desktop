using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        Button ActionButton(string name, Action action)
        {
            var button = new Button { Content = name, Padding = new Thickness(7,3,7,3),
                FontSize = 12, Foreground = Brush("Violet") };
            button.Click += (_,e) => action();
            return button;
        }

        const string CopyFailed = "Clipboard unavailable. Try again.";
        bool TryCopyText(Func<string> source) => TextClipboard.TryCopy(Window,source);

        void CopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!TryCopyText(() => text)) Notice(CopyFailed);
            else if (Label("Notice").Text == CopyFailed) Notice("");
        }

        TextBox Plain(string text)
        {
            var body = new TextBox {
                Text = text, IsReadOnly = true, IsUndoEnabled = false, BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Foreground = Brush("Ink"), FontSize = 16,
                TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0)
            };
            AutomationProperties.SetAutomationId(body,"MessageBody");
            return body;
        }

        internal void AddFleetMessage(string author, string text, bool user = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var panel = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(2,0,0,6) };
            if (!user) {
                var copy = ActionButton("Copy", () => CopyText(text));
                DockPanel.SetDock(copy, Dock.Right);
                header.Children.Add(copy);
            }
            header.Children.Add(new TextBlock {
                Text = string.IsNullOrWhiteSpace(author) ? (user ? "You · Fleet" : "Fleet") : author,
                FontWeight = FontWeights.SemiBold,
                Foreground = user ? Brush("Muted") : new SolidColorBrush(Color.FromRgb(0x1D,0x5A,0x9A)),
                VerticalAlignment = VerticalAlignment.Center
            });
            panel.Children.Add(header);
            panel.Children.Add(Plain(text));
            Get<StackPanel>("Messages").Children.Add(new Border {
                Background = user ? new SolidColorBrush(Color.FromRgb(241,240,251)) : new SolidColorBrush(Color.FromRgb(0xEA,0xF4,0xFF)),
                BorderBrush = user ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(0xC4,0xDD,0xF7)),
                BorderThickness = user ? new Thickness(0) : new Thickness(1),
                CornerRadius = new CornerRadius(15), Padding = new Thickness(15,13,15,15),
                Margin = new Thickness(0,0,0,12), Child = panel
            });
            Get<ScrollViewer>("Scroll").ScrollToEnd();
        }

        Action<bool> AddMessage(Turn turn, bool streaming = false, StackPanel liveChat = null)
        {
            bool user = turn.Role != "assistant";
            var panel = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(2,0,0,6) };
            var copy = ActionButton("Copy", () => CopyText(turn.Text));
            if (liveChat!=null) copy.Style=(Style)Window.FindResource(typeof(Button));
            if (!user) {
                if (liveChat==null) AddAnswerMenu(header,turn);
                DockPanel.SetDock(copy, Dock.Right);
                header.Children.Add(copy);
                header.Children.Add(new Image { Source = Window.Icon, Width = 18, Height = 18, Margin = new Thickness(0,0,8,0) });
            }
            string author = turn.Role == "tool" ? "Tool result" : user ? "You" : "Arcane";
            header.Children.Add(new TextBlock { Text = author, FontWeight = FontWeights.SemiBold,
                Foreground = user ? Brush("Muted") : Brush("Violet"), VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(header);
            foreach (var file in turn.Files) {
                if (file.Preview != null) panel.Children.Add(new Image { Source = file.Preview, MaxWidth = 160, MaxHeight = 110,
                    HorizontalAlignment = HorizontalAlignment.Left });
                panel.Children.Add(new TextBlock { Text = file.Kind + "  ·  " + file.Name,
                    FontSize = 13, Margin = new Thickness(0,2,0,6), Foreground = Brush("Violet"), TextWrapping = TextWrapping.Wrap });
            }
            var thoughts = new TextBlock { Foreground = Brush("Muted"), Margin = new Thickness(22,6,0,8), TextWrapping = TextWrapping.Wrap };
            var section = new Expander { Content = thoughts, Visibility = Visibility.Collapsed,
                Foreground = Brush("Muted"), Margin = new Thickness(0,0,0,9) };
            if (!user) panel.Children.Add(section);
            var body = Plain(turn.Text);
            if (liveChat!=null && !user) body.Name="WorkLiveText";
            if (turn.Building && streaming) body.Text="Creating your file…";
            panel.Children.Add(body);
            (liveChat ?? Get<StackPanel>("Messages")).Children.Add(new Border {
                Background = user ? new SolidColorBrush(Color.FromRgb(241,240,251)) : Brushes.Transparent,
                CornerRadius = new CornerRadius(15), Padding = new Thickness(15,13,15,15),
                Margin = new Thickness(0,0,0,12), Child = panel
            });
            if (user) return null;
            int shown = turn.Text.Length;
            Action<bool> update = final => {
                copy.Visibility = turn.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                section.Header = !final && turn.Text.Length == 0 ? "Thinking…" : "Reasoning";
                section.Visibility = string.IsNullOrWhiteSpace(turn.Reasoning) ? Visibility.Collapsed : Visibility.Visible;
                if (section.IsExpanded || final) thoughts.Text = turn.Reasoning;
                if (turn.Building && !final) return;
                if (turn.Building) { body.Text=turn.Text; shown=turn.Text.Length; }
                body.Visibility = turn.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                if (shown < turn.Text.Length) body.AppendText(turn.Text.Substring(shown));
                shown = turn.Text.Length;
                // Live peer text is display-only. Never offer actions from local chat.
                if (liveChat!=null) return;
                if (!final) return;
                if (!string.IsNullOrWhiteSpace(turn.Text) && !turn.Building) {
                    AutomationProperties.SetAutomationId(copy,"CopyAnswer");
                    Button listen = null;
                    listen = ActionButton("Read aloud", async () => await PlaySpeech(turn.Text, listen, services.Voice, services.Native));
                    AutomationProperties.SetAutomationId(listen,"ReadAloud");
                    DockPanel.SetDock(listen,Dock.Right);
                    header.Children.Insert(1, listen);
                    if (streaming && (services.ReadReplies || turn.ReadOnce) && Window.IsVisible && Window.WindowState!=WindowState.Minimized &&
                        !closing && !Editing && AutoRead(turn,Options))
                        _ = PlaySpeech(turn.Text,listen,services.Voice,services.Native);
                }
                if (turn.Creation != null) {
                    ShowCreation(panel,turn,body);
                } else if (turn.Building && turn.Text.Length!=0) {
                    panel.Children.Remove(body);
                    panel.Children.Add(new Expander { Header="View response",Content=body,Foreground=Brush("Muted") });
                } else if (HasMarkup(turn.Text)) {
                    panel.Children.Remove(body);
                    RenderMarkdown(panel, turn.Text);
                }
                OfferFile(panel,turn);
                if (turn.Sources!=null || turn.FreshBrowserData)
                    panel.Children.Add(new TextBlock { Text="Project"+(turn.Sources==null ? "" : " · "+turn.Sources)+
                        (turn.FreshBrowserData ? " · Separate browser data" : ""),FontSize=12,Foreground=Brush("Muted"),
                        TextWrapping=TextWrapping.Wrap, Margin=new Thickness(2,6,0,0) });
                bool last = History.LastOrDefault() == turn;
                if (turn.ShortenedExchanges>0 && (last || advanced))
                    panel.Children.Add(new TextBlock {
                        Text="Earlier messages shortened for this reply. Your full chat is still here.",
                        Foreground=Brush("Muted"), FontSize=12, Margin=new Thickness(2,9,2,0), TextWrapping=TextWrapping.Wrap,
                        ToolTip="The model saw a shorter history. Repeat important details if needed. Change automatic compaction in Chat options."
                    });
                if (advanced && !string.IsNullOrEmpty(turn.Metrics))
                    panel.Children.Add(new TextBlock { Text = turn.Metrics, Foreground = Brush("Muted"),
                        FontSize = 12, Margin = new Thickness(2,9,2,0), TextWrapping = TextWrapping.Wrap,
                        ToolTip = "Decode measures generation after the prompt. Prompt time includes cache restoration. Overall includes prompt processing. Context includes prompt and output tokens." });
                if (advanced && turn.Measurement!=null) {
                    var save=ActionButton("Save performance data…",()=>BenchmarkExport.Save(Window,turn.Measurement));
                    AutomationProperties.SetAutomationId(save,"SavePerformanceData");
                    save.HorizontalAlignment=HorizontalAlignment.Left;
                    save.ToolTip="Save timings, token counts, GPU class and model hints to JSON for ML Bottleneck. No chat text, paths or automatic uploads.";
                    panel.Children.Add(save);
                }
                if (turn.Calls.Count != 0) ToolRequests(panel, turn, last);
                if (!string.IsNullOrEmpty(turn.Notice)) {
                    var warning=new DockPanel();
                    if (last && turn.HitReplyLimit>0) {
                        var change=ActionButton("Change limit",()=>{
                            if (Busy || turn!=History.LastOrDefault()) return;
                            FullWindow();
                            EditOptions(Options,sessionLimit);
                            Get<ComboBox>("Budget").Focus();
                        });
                        AutomationProperties.SetName(change,"Change reply limit");
                        DockPanel.SetDock(change,Dock.Right);
                        warning.Children.Add(change);
                    }
                    warning.Children.Add(new TextBlock { Foreground = Brushes.SaddleBrown, Text = turn.Notice,
                        TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(2,8,2,4) });
                    panel.Children.Add(warning);
                }
                if (turn.Creation == null && last && History.Count >= 2 && History[History.Count-2].Role == "user") {
                    Button RetryButton(int limit)
                    {
                        var button=ActionButton(limit==0 ? "Retry" : "Retry with "+limit.ToString("N0")+" tokens", async () => {
                            if (Busy || turn != History.LastOrDefault()) return;
                            if (Prompt.Text.Length > 0 || pending.Count > 0) { Notice("Send or clear your draft before retrying."); return; }
                            await SendMessage(History[History.Count-2],limit);
                        });
                        button.Margin=new Thickness(0,6,6,0);
                        button.HorizontalAlignment=HorizontalAlignment.Left;
                        AutomationProperties.SetAutomationId(button,limit==0 ? "RetryAnswer" : "RetryFile");
                        return button;
                    }
                    if (turn.FileRetryLimit>0) panel.Children.Add(RetryButton(turn.FileRetryLimit));
                    panel.Children.Add(RetryButton(0));
                }
            };
            update(!streaming);
            return update;
        }

        void ToolRequests(StackPanel panel, Turn reply, bool last)
        {
            var answers = new List<TextBox>();
            foreach (var call in reply.Calls) {
                panel.Children.Add(new TextBlock { Text = "Requested function · " + call.Name, TextWrapping = TextWrapping.Wrap,
                    FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,8,0,4) });
                CodeBlock(panel,"Arguments",call.Arguments);
                if (!last) continue;
                var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                    Style = (Style)Window.Resources["Input"], MinHeight = 42, MaxHeight = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                AutomationProperties.SetName(box,"Result for " + call.Name);
                answers.Add(box);
                panel.Children.Add(box);
            }
            if (!last) return;
            panel.Children.Add(new TextBlock { Text = "No function was run. Enter each result above to continue.", TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("Muted"), FontSize = 13, Margin = new Thickness(0,5,0,0) });
            var submit = ActionButton("Send results", async () => {
                if (Busy || History.LastOrDefault() != reply) return;
                if (answers.Any(b => string.IsNullOrWhiteSpace(b.Text))) { Notice("Provide each requested result first."); return; }
                for (int i = 0; i < answers.Count; i++)
                    History.Add(new Turn("tool", answers[i].Text) { ToolId = reply.Calls[i].Id });
                await Run(null, continuation: true);
            });
            submit.HorizontalAlignment = HorizontalAlignment.Left;
            panel.Children.Add(submit);
        }

        // Construct only WPF text primitives. Never interpret model output as XAML, HTML or a command.
        static readonly Regex Inline = new Regex(@"(\*\*[^*\n]+\*\*|`[^`\n]+`|\*[^*\n]+\*)");
        static bool HasMarkup(string text) => text.Contains("```") || Inline.IsMatch(text) ||
            Regex.IsMatch(text, @"(?m)^(#{1,6}|-|\*) ");

        void RenderMarkdown(StackPanel panel, string text)
        {
            var code = new StringBuilder();
            string language = null;
            foreach (var line in text.Replace("\r","").Split('\n')) {
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) {
                    if (language == null) language = line.TrimStart().Substring(3).Trim();
                    else {
                        CodeBlock(panel, language, code.ToString().TrimEnd('\n'));
                        language = null;
                        code.Clear();
                    }
                } else if (language != null) code.Append(line).Append('\n');
                else {
                    var p = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 16,
                        Margin = new Thickness(2,0,0,3) };
                    string value = line;
                    if (string.IsNullOrWhiteSpace(value)) { p.Height = 6; }
                    else if (Regex.IsMatch(value, @"^#{1,6} ")) {
                        value = value.TrimStart('#',' ');
                        p.FontSize = 19;
                        p.FontWeight = FontWeights.SemiBold;
                    } else if (value.StartsWith("- ") || value.StartsWith("* ")) value = "•  " + value.Substring(2);
                    foreach (var part in Inline.Split(value)) {
                        if (part.Length == 0) continue;
                        if (part.Length > 2 && part[0] == '`' && part.EndsWith("`"))
                            p.Inlines.Add(new Run(part.Trim('`')) { FontFamily = new FontFamily("Consolas"), Background = Brushes.Lavender });
                        else if (part.Length > 4 && part.StartsWith("**") && part.EndsWith("**"))
                            p.Inlines.Add(new Bold(new Run(part.Substring(2,part.Length-4))));
                        else if (part.Length > 2 && part.StartsWith("*") && part.EndsWith("*"))
                            p.Inlines.Add(new Italic(new Run(part.Substring(1,part.Length-2))));
                        else p.Inlines.Add(new Run(part));
                    }
                    panel.Children.Add(p);
                }
            }
            if (language != null) CodeBlock(panel,language,code.ToString().TrimEnd('\n'));
        }

        void CodeBlock(StackPanel panel, string language, string code)
        {
            var contents = new DockPanel();
            var bar = new DockPanel { Margin = new Thickness(0,0,0,6) };
            var copy = ActionButton("Copy code", () => CopyText(code));
            DockPanel.SetDock(copy,Dock.Right);
            bar.Children.Add(copy);
            bar.Children.Add(new TextBlock { Text = language.Length > 0 ? language : "Code", FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });
            DockPanel.SetDock(bar,Dock.Top);
            contents.Children.Add(bar);
            var content = Plain(code);
            AutomationProperties.SetAutomationId(content,"CodeBlock");
            content.FontFamily = new FontFamily("Consolas");
            content.FontSize = 14;
            content.TextWrapping = TextWrapping.NoWrap;
            content.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            contents.Children.Add(content);
            panel.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(242,243,250)),
                CornerRadius = new CornerRadius(9), Padding = new Thickness(12,7,12,12), Margin = new Thickness(0,6,0,10), Child = contents });
        }
    }
}
