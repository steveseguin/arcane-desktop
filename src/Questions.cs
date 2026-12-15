using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    internal sealed class EventPosition
    {
        internal readonly string Instance;
        internal readonly long Cursor;
        internal EventPosition(string instance,long cursor) {Instance=instance;Cursor=cursor;}
    }

    internal sealed class EventPage
    {
        internal readonly object Data;
        internal readonly string Instance;
        internal readonly long Cursor,Latest;
        internal readonly bool More,Lost;
        internal EventPage(object response)
        {
            Instance=Json.Str(response,"instanceId");
            Data=Json.Get(response,"payload");
            if (!(Json.Get(Data,"events") is object[]) ||
                !long.TryParse(Convert.ToString(Json.Get(Data,"cursor")),out Cursor) ||
                !long.TryParse(Convert.ToString(Json.Get(Data,"latestCursor")),out Latest) || Cursor<0 || Latest<Cursor)
                throw new InvalidDataException("Update SSNapp to read recent messages.");
            More=Json.Flag(Data,"hasMore");
            Lost=Json.Flag(Data,"historyLost");
        }

        internal long Start(EventPosition last,bool since)
        {
            if (since && last!=null && Instance==last.Instance && Latest>=last.Cursor) return last.Cursor;
            return Math.Max(0,Latest-12);
        }

        internal static string Clean(string value,int limit)
        {
            if (string.IsNullOrEmpty(value)) return "";
            string line=Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(value,@"<[^<>]{1,512}>"," ")),@"\s+"," ").Trim();
            return line.Length>limit ? line.Substring(0,limit)+"…" : line;
        }
        internal static string Message(object data) => Clean(Json.Str(data,"chatmessage") ?? Json.Str(data,"summary"),480);

        internal IEnumerable<string> Questions(long after)
        {
            foreach (object item in (object[])Json.Get(Data,"events")) {
                if (!long.TryParse(Convert.ToString(Json.Get(item,"id")),out long id) || id<=after || id>Cursor) continue;
                after=id;
                var data=Json.Get(item,"data");
                string message=Message(data);
                if (!Regex.IsMatch(message,@"[?？؟]|(?i)^(?:how|where|why|who|what|when|which|can you|could you|does anyone)\b")) continue;
                string author=Clean(Json.Str(data,"chatname"),36);
                yield return author.Length==0 ? message : author+" · "+message;
            }
        }
    }

    internal sealed partial class ChatWindow
    {
        CancellationTokenSource watching;
        readonly List<string> questions=new List<string>();
        int unseen;
        TextBox questionList;
        bool QuestionRequest(string text,bool spoken=false)
        {
            if (!LocalChat || pending.Count>0) return false;
            bool stop=Regex.IsMatch(text,@"(?i)^stop (?:watching|monitoring)(?: ssnapp)?(?: for)?(?: questions)?[.!]?$");
            if (!stop && !Regex.IsMatch(text,@"(?i)^(?:please )?(?:tell me (?:when|whenever) someone asks a question|(?:watch|monitor)(?: ssnapp)? for questions)(?: (?:in|on) ssnapp)?[.!]?$")) return false;
            if (spoken) CloseCapture();
            if (stop) {StopQuestions();Notice("Question alerts are off.",true);}
            else if (watching!=null) ShowQuestions();
            else if (!OfferQuestions()) return true;
            if (!spoken) Prompt.Clear();
            return true;
        }

        bool OfferQuestions()
        {
            var app=EnabledApp(AppGuide.Social);
            if (app?.Program==null || server!=null) {
                Notice("In Apps, enable SSNapp with its local setup to watch for questions.");
                return false;
            }
            var dialog=AppDialog("Watch SSNapp for questions?",out var body);
            AppHint(body,"Check new chat messages on this PC until you stop or close Desktop. Arcane looks for question marks and common English phrases. It may miss some questions.");
            AppHint(body,"The latest 20 questions stay in memory. Nothing goes to a model. Open the alert above your chat to read them.");
            var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            body.Children.Add(actions);
            AppAction(actions,"Cancel",dialog.Close);
            AppAction(actions,"Start watching",()=>dialog.DialogResult=true,true);
            if (dialog.ShowDialog()!=true || closing || EnabledApp(AppGuide.Social)!=app || server!=null) return false;
            _=WatchQuestions(app);
            return true;
        }

        void ShowQuestions()
        {
            if (watching==null || questionList!=null) return;
            var dialog=AppDialog("SSNapp questions",out var body);
            AppHint(body,"Newest first. Stopping clears this list.");
            questionList=AppField(body,220);
            questionList.IsReadOnly=true;
            var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            body.Children.Add(actions);
            AppAction(actions,"Stop watching",()=>{StopQuestions();dialog.Close();});
            AppAction(actions,"Done",dialog.Close,true);
            UpdateQuestions();
            try {dialog.ShowDialog();}
            finally {questionList=null;}
        }

        void UpdateQuestions()
        {
            if (questionList!=null) {
                questionList.Text=questions.Count==0 ? "Waiting for a question…" : string.Join("\n\n",questions);
                unseen=0;
            }
            Label("QuestionStatus").Text=unseen==0 ? "Watching SSNapp for questions" :
                "SSNapp · "+unseen+(unseen==1 ? " new question" : " new questions");
        }

        internal void StopQuestions()
        {
            var old=watching;
            watching=null;
            old?.Cancel();
            Get<DockPanel>("QuestionBar").Visibility=Visibility.Collapsed;
            questions.Clear();
            unseen=0;
            Label("QuestionStatus").Text="";
            if (questionList!=null) questionList.Text="Watching stopped.";
        }

        // A single read-only long poll uses no inference or chat context.
        internal async Task WatchQuestions(AppProfile app)
        {
            if (watching!=null || app.Program==null || app.Name!=AppGuide.Social || server!=null) return;
            using (var current=watching=new CancellationTokenSource())
            using (var client=new AppConnection(app)) {
                var token=current.Token;
                Label("QuestionStatus").Text="Connecting to SSNapp…";
                Get<DockPanel>("QuestionBar").Visibility=Visibility.Visible;
                try {
                    await Task.Run(()=>client.Discover(token),token);
                    var tail=await Task.Run(()=>client.Events(0,1,false,token),token);
                    token.ThrowIfCancellationRequested();
                    long after=tail.Latest;
                    UpdateQuestions();
                    while (!token.IsCancellationRequested) {
                        var page=await Task.Run(()=>client.Events(after,12,true,token),token);
                        token.ThrowIfCancellationRequested();
                        if (page.Instance!=tail.Instance || page.Cursor<after) throw new IOException("SSNapp restarted.");
                        if (page.Lost) Notice("SSNapp dropped some older events. Some questions may be missing.");
                        foreach (string question in page.Questions(after)) {
                            questions.Insert(0,question);
                            if (questions.Count>20) questions.RemoveAt(20);
                            unseen++;
                        }
                        after=page.Cursor;
                        UpdateQuestions();
                        await Task.Delay(page.More ? 100 : 500,token);
                    }
                } catch (Exception) {
                    if (!token.IsCancellationRequested) Notice("Question alerts stopped. Check SSNapp and its local API, then start again.");
                } finally {if (watching==current) StopQuestions();}
            }
        }
    }
}
