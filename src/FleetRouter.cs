using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    internal enum FleetAction { Status, Peer, Conflicts, Inbox, Clarify, Dm, Handoff, Chat }

    // Speech is always ready to read aloud. Only Dm, Handoff and Chat send anything.
    internal sealed class FleetIntent
    {
        internal FleetAction Action;
        internal string PeerId, Text, Speech;
        internal bool Sends => Action==FleetAction.Dm || Action==FleetAction.Handoff || Action==FleetAction.Chat;
    }

    // Turns one spoken sentence into a fleet action, or null for ordinary chat.
    // A sentence must name a known peer or use an explicit fleet phrase, because
    // a sent message cannot be recalled.
    internal static class FleetRouter
    {
        const RegexOptions Loose=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.Singleline;
        const string Now=@"(?: right now| now| at the moment| currently| today)?";
        const string All=@"(?:everyone|everybody|(?:the )?(?:whole |entire )?(?:room|fleet)|(?:all|every)(?: of)?(?: the)? (?:agents?|peers?))\b(?!')";
        static Regex Rule(string pattern) => new Regex(@"\A(?:"+pattern+@")\z",Loose);

        static readonly Regex Lead=new Regex(@"\A(?:(?:hey|hi|ok|okay|alright|um|uh|so|please|now|arcane|(?:can|could|would|will) you|i(?: want|'d like) you to|go ahead and)\b[,.!]?\s+)+",Loose);
        static readonly Regex Online=Rule(
            @"(?:who(?:'s|s| is| are)?(?: all| else)? (?:online|connected|available|around|(?:in|on) the (?:fleet|room)))"+Now+
            @"|(?:list|show|check)(?: me)?(?: the| my)? (?:fleet(?: status)?|peers|online agents|agents)"+
            @"|(?:what(?:'s|s| is) )?(?:the |my )?fleet(?:'s)? (?:status|roster|report|summary)"+
            @"|(?:what(?:'s|s| is) )?(?:the )?status of (?:the|my) (?:fleet|agents)"+
            @"|what(?:'s|s| is| are) (?:everyone|everybody|the (?:fleet|agents)) (?:working on|doing|up to)"+Now+
            @"|how(?:'s|s| is) the fleet(?: doing)?"+Now);
        static readonly Regex Overlaps=Rule(
            @"(?:(?:are|is) there|do we have|does anyone have|show(?: me)?|list|check(?: for)?|any|find)(?: any| the)? "+
            @"(?:(?:file|path|work|fleet|edit|ownership) )?(?:conflicts?|overlaps?|overlapping (?:files|work|paths))"+
            @"(?: (?:in|across|on) the fleet| between (?:the )?(?:agents|peers))?"+Now);
        static readonly Regex InboxQuery=Rule(
            @"(?:check|read|show(?: me)?|list|summarize)(?: my| the)? (?:(?:unread|new|pending|latest|recent) )?(?:fleet )?(?:inbox|messages|mail|handoffs|replies)"+Now+
            @"|(?:(?:are|is) there|do i have|any)(?: any)? (?:new |unread |pending |recent )?fleet (?:messages|mail|handoffs|replies|updates)"+Now+
            @"|what(?:'s|s| is) in (?:my|the) fleet inbox"+Now+
            @"|what did (?:the )?(?:fleet|other agents|peers) say"+Now);
        static readonly Regex[] Questions={
            Rule(@"what(?:'s|s| is| are) (?<p>.+?) (?:working on|doing|up to|busy with)"+Now),
            Rule(@"(?:(?:what(?:'s|s| is)|get|give me|check|show(?: me)?) )?(?:the )?(?:current )?status (?:of|on|for) (?<p>.+?)"+Now),
            Rule(@"(?:(?:what(?:'s|s| is)|get|check|show(?: me)?) )?(?<p>.+?)(?:'s)? (?:current )?status"+Now),
            Rule(@"how(?:'s|s| is) (?<p>.+?)(?: doing| going| getting on)?"+Now),
            Rule(@"check (?:in )?on (?<p>.+)"),
            Rule(@"is (?<p>.+?) (?:still )?(?:online|connected|busy|idle|available|working)"+Now)
        };
        static readonly Regex[] Broadcasts={
            Rule(@"broadcast\b(?: (?:this |that |a message )?to "+All+@")?(?<m>.*)"),
            Rule(@"let "+All+@" know\b(?<m>.*)"),
            Rule(@"(?:tell|ask|message|notify|(?:send|announce|say)(?: (?:a |this )?message)? to) "+All+"(?<m>.*)")
        };
        static readonly Regex HandoffTo=Rule(@"(?:hand[ -]?(?:off|over)|hand (?:this|it|that) (?:off|over)|delegate)(?: (?:this|it|that))? to (?<r>.+)");
        static readonly Regex HandoffTask=Rule(@"(?:hand[ -]?(?:off|over)|delegate) (?<m>.+) to (?<p>.+)");
        static readonly Regex LetKnow=Rule(@"let (?<p>.+?) know\b(?<m>.*)");
        static readonly Regex SendNoun=Rule(@"send (?<p>.+?) (?:a|this) (?:message|dm|note)\b(?<m>.*)");
        static readonly Regex Direct=Rule(@"(?:tell|ask|message|dm|ping|notify|say to|send(?: (?:a |this )?(?:message|dm|note))? to) (?<r>.+)");

        internal static FleetIntent Route(string transcript,FleetRoster roster)
        {
            if (roster==null || string.IsNullOrWhiteSpace(transcript) || transcript.Length>4000) return null;
            string text=Lead.Replace(transcript.Replace('\u2019','\'').Trim(),"");
            string question=Regex.Replace(text.TrimEnd('.','?','!',' '),@"[\s,]+"," ");
            if (Online.IsMatch(question)) return Say(FleetAction.Status,Summary(roster));
            if (Overlaps.IsMatch(question)) return Say(FleetAction.Conflicts,Conflicts(roster));
            if (InboxQuery.IsMatch(question)) return Say(FleetAction.Inbox,"");
            foreach (var rule in Questions) {
                var match=rule.Match(question);
                if (!match.Success) continue;
                var peers=Find(Regex.Replace(match.Groups["p"].Value,@"'s\z",""),roster,false);
                if (peers.Length==1) return Say(FleetAction.Peer,Describe(peers[0],roster),peers[0].Id);
                if (peers.Length>1) return Choose(peers);
            }
            foreach (var rule in Broadcasts) {
                var match=rule.Match(text);
                if (match.Success) return Broadcast(Message(match.Groups["m"].Value),roster);
            }
            var part=HandoffTo.Match(text);
            if (part.Success) return Split(part.Groups["r"].Value,roster,FleetAction.Handoff);
            part=HandoffTask.Match(text);
            if (part.Success) return Whole(part,roster,FleetAction.Handoff);
            foreach (var rule in new[]{LetKnow,SendNoun}) {
                part=rule.Match(text);
                if (part.Success) return Whole(part,roster,FleetAction.Dm);
            }
            part=Direct.Match(text);
            return part.Success ? Split(part.Groups["r"].Value,roster,FleetAction.Dm) : null;
        }

        // Routes and performs one utterance. Null means the local model should answer.
        internal static FleetIntent Handle(string transcript,FleetBridge bridge)
        {
            if (bridge==null) return null;
            var roster=bridge.GetRoster();
            var intent=Route(transcript,roster);
            if (intent==null) return null;
            if (intent.Action==FleetAction.Inbox)
                return Say(FleetAction.Inbox,SummarizeInbox(bridge.ReadPendingReplies(consume:false),roster));
            return intent.Sends ? Dispatch(intent,bridge) : intent;
        }

        // Executes a previously routed mutating fleet intent (DM, handoff, or room chat).
        internal static FleetIntent Dispatch(FleetIntent intent,FleetBridge bridge)
        {
            if (intent==null || !intent.Sends) return intent;
            if (bridge==null) return Say(FleetAction.Clarify,"I couldn't queue that fleet message. Nothing was sent.",intent.PeerId);
            try {
                if (intent.Action==FleetAction.Dm) bridge.SendDm(intent.PeerId,intent.Text);
                else if (intent.Action==FleetAction.Handoff) bridge.SendHandoff(intent.PeerId,intent.Text);
                else bridge.SendChat(intent.Text);
                return intent;
            } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                return Say(FleetAction.Clarify,"I couldn't queue that fleet message. Nothing was sent.",intent.PeerId);
            }
        }

        internal static string ConfirmPrompt(FleetIntent intent,FleetRoster roster)
        {
            if (intent==null || !intent.Sends) return "";
            string body=Clean(intent.Text,120);
            if (intent.Action==FleetAction.Chat)
                return "Send to everyone: \""+body+"\"? Say send to confirm, or cancel.";
            var peer=roster?.Peers?.FirstOrDefault(p=>string.Equals(p.Id,intent.PeerId,StringComparison.Ordinal));
            string target=peer!=null ? Name(peer) : Clean(intent.PeerId,40);
            string verb=intent.Action==FleetAction.Handoff ? "Hand off to " : "Send to ";
            return verb+target+": \""+body+"\"? Say send to confirm, or cancel.";
        }

        // Parses an explicit spoken confirmation or cancellation for a pending voice-to-fleet send.
        internal static bool? ParseConfirmation(string transcript)
        {
            if (string.IsNullOrWhiteSpace(transcript)) return null;
            string s=Regex.Replace(transcript.Trim().ToLowerInvariant(),@"[^\w\s']+"," ").Trim();
            s=Regex.Replace(s,@"\s+"," ");
            if (s.Length==0) return null;
            if (s=="yes" || s=="yep" || s=="yeah" || s=="sure" || s=="ok" || s=="okay" ||
                s=="send" || s=="send it" || s=="confirm" || s=="go ahead" || s=="do it" ||
                s=="yes send" || s=="yes send it" || s=="yes please" || s=="confirm send")
                return true;
            if (s=="no" || s=="nope" || s=="cancel" || s=="cancel it" || s=="stop" || s=="abort" ||
                s=="skip" || s=="never mind" || s=="nevermind" || s=="don't" || s=="do not" ||
                s=="don't send" || s=="do not send" || s=="no cancel")
                return false;
            return null;
        }

        static FleetIntent Say(FleetAction action,string speech,string peer=null) => new FleetIntent {Action=action,Speech=speech,PeerId=peer};
        static FleetIntent Choose(FleetPeer[] peers) =>
            Say(FleetAction.Clarify,"Did you mean "+Join(peers.Take(4).Select(Name),"or")+"?");

        static string Message(string text)
        {
            text=text.Trim().TrimStart(',',':',';','.','-','\u2013','\u2014',' ','\t','\r','\n');
            text=Regex.Replace(text,@"\A(?:that|to|saying(?: that)?|to say)\b[,:]?\s+","",Loose).Trim();
            if (text.Length>1 && (text[0]=='"' && text[text.Length-1]=='"' || text[0]=='\u201C' && text[text.Length-1]=='\u201D'))
                text=text.Substring(1,text.Length-2).Trim();
            return text.Any(char.IsLetterOrDigit) ? text : "";
        }

        static FleetIntent Broadcast(string message,FleetRoster roster)
        {
            if (message.Length==0) return Say(FleetAction.Clarify,"What should I tell everyone?");
            // Unlike a direct message, room chat does not wait for absent peers.
            if (!roster.Live) return Say(FleetAction.Clarify,NotLive(roster)+" I didn't send that.");
            if (!(roster.Peers ?? Array.Empty<FleetPeer>()).Any(peer=>peer!=null && peer.Online)) return Say(FleetAction.Clarify,"Nobody else is online, so I didn't send that.");
            return new FleetIntent {Action=FleetAction.Chat,Text=message,Speech="Sending that to everyone."};
        }

        static FleetIntent Whole(Match match,FleetRoster roster,FleetAction action)
        {
            var peers=Find(match.Groups["p"].Value,roster,true);
            return peers.Length==0 ? null : Send(peers,Message(match.Groups["m"].Value),roster,action);
        }

        static FleetIntent Send(FleetPeer[] peers,string message,FleetRoster roster,FleetAction action)
        {
            if (peers.Length>1) return Choose(peers);
            var peer=peers[0];
            if (peer.Self) return Say(FleetAction.Clarify,Name(peer)+" is this computer's own fleet session, so I didn't send anything.",peer.Id);
            if (message.Length==0)
                return Say(FleetAction.Clarify,"What should I "+(action==FleetAction.Handoff ? "hand off to " : "tell ")+Name(peer)+"?",peer.Id);
            string speech=!roster.Live ? NotLive(roster)+" I queued that for "+Name(peer)+"." :
                !peer.Online ? Name(peer)+" is offline. I queued that until they reconnect." :
                (action==FleetAction.Handoff ? "Handing that off to " : "Sending that to ")+Name(peer)+".";
            return new FleetIntent {Action=action,PeerId=peer.Id,Text=message,Speech=speech};
        }

        // Finds where the peer's name ends and the message starts.
        static FleetIntent Split(string rest,FleetRoster roster,FleetAction action)
        {
            var ends=new List<int>();
            foreach (Match word in Regex.Matches(rest,@"\S+")) {
                if (Regex.IsMatch(word.Value,@"'s\W*\z",Loose)) break; // "tell Cloud's owner" names someone else
                ends.Add(word.Index+word.Length);
                if (ends.Count==7 || Regex.IsMatch(word.Value,@"[,:;.!?]\z")) break;
            }
            // An exact name wins, then the start of one, then a likely mishearing.
            var found=ends.Select(end=>new {end,hits=Score(rest.Substring(0,end),roster)}).Where(item=>item.hits.Score>0)
                .OrderByDescending(item=>item.hits.Score/1000).ThenByDescending(item=>item.hits.Score<1000 ? item.hits.Score/10 : 0)
                .ThenBy(item=>item.hits.Score<1000 ? item.end : -item.end).FirstOrDefault();
            return found==null ? null : Send(Prefer(found.hits.Peers,true),Message(rest.Substring(found.end)),roster,action);
        }

        static FleetPeer[] Find(string name,FleetRoster roster,bool sending) => Prefer(Score(name,roster).Peers,sending);

        static FleetPeer[] Prefer(FleetPeer[] peers,bool sending)
        {
            foreach (var filter in new Func<FleetPeer,bool>[]{peer=>!sending || !peer.Self,peer=>peer.Online,peer=>peer.Role!="dashboard"})
                if (peers.Length>1 && peers.Any(filter)) peers=peers.Where(filter).ToArray();
            return peers;
        }

        // Words that cannot identify a peer by themselves. "Arcane" is this app,
        // and a browser dashboard introduces its user as "You".
        static readonly HashSet<string> Common=new HashSet<string>(("a ag ai agent agents all an and anyone arcane box computer dashboard desktop "+
            "everybody everyone fleet he her him in it machine main me my node of on our pc peer peers room server she someone that the "+
            "them they this to us we you your yourself").Split(' '));
        static readonly HashSet<string> Nouns=new HashSet<string>("agent box computer machine node peer server session".Split(' '));
        static readonly string[] Small=("zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen "+
            "sixteen seventeen eighteen nineteen").Split(' ');
        static readonly string[] Tens="twenty thirty forty fifty sixty seventy eighty ninety".Split(' ');

        sealed class Word { internal string Text; internal bool Starts; }

        // "TurinD8" gives turin, d, 8. Spoken "B seventy" gives b, 70.
        static List<Word> Words(string text)
        {
            var words=new List<Word>();
            bool tens=false;
            foreach (Match token in Regex.Matches(text.ToLowerInvariant(),@"[\p{L}\p{N}]+")) {
                bool starts=true;
                foreach (Match piece in Regex.Matches(token.Value,@"\p{N}+|\p{L}+")) {
                    int unit=Array.IndexOf(Small,piece.Value), ten=Array.IndexOf(Tens,piece.Value);
                    if (tens && unit>0 && unit<10) words[words.Count-1].Text=((words[words.Count-1].Text[0]-'0')*10+unit).ToString();
                    else words.Add(new Word {Starts=starts,Text=ten>=0 ? ((ten+2)*10).ToString() : unit>=0 ? unit.ToString() : piece.Value});
                    tens=ten>=0;
                    starts=false;
                }
            }
            return words;
        }
        static string Compact(IEnumerable<Word> words) => string.Concat(words.Select(word=>word.Text));

        // Every run of words in an ID or display name can identify the peer.
        static IEnumerable<string> Runs(string text)
        {
            var words=Words(text);
            for (int i=0;i<words.Count;i++) for (int count=1;i+count<=words.Count;count++) {
                var run=words.Skip(i).Take(count).ToArray();
                string value=Compact(run);
                bool letters=value.Any(char.IsLetter), digits=value.Any(char.IsDigit);
                if (run.All(word=>Common.Contains(word.Text)) || value.Length<(letters && digits ? 2 : 3) || letters && !run[0].Starts) continue;
                yield return value;
            }
        }

        static IEnumerable<KeyValuePair<string,int>> Aliases(FleetPeer peer)
        {
            IEnumerable<KeyValuePair<string,int>> Weigh(IEnumerable<string> names,int weight) =>
                names.Select(name=>new KeyValuePair<string,int>(name,weight));
            var aliases=Weigh(Runs(peer.Id),3).Concat(Weigh(Runs(peer.Name),2));
            if (peer.Work==null || peer.Expired) return aliases;
            return aliases.Concat(Weigh(new[]{peer.Work.Lane,peer.Work.Repo}.Where(value=>!string.IsNullOrWhiteSpace(value)).Select(value=>Words(value))
                .Where(words=>!words.All(word=>Common.Contains(word.Text))).Select(Compact).Where(value=>value.Length>2),1));
        }

        struct Hits { internal int Score; internal FleetPeer[] Peers; }

        // 300x is an exact name, 200x the start of one and below 1000 a mishearing.
        // The last digit ranks an ID over a display name over a lane or repo.
        static Hits Score(string spoken,FleetRoster roster)
        {
            var words=Words(spoken);
            while (words.Count>1 && (words[0].Text=="the" || words[0].Text=="our" || words[0].Text=="my")) words.RemoveAt(0);
            while (words.Count>1 && Nouns.Contains(words[words.Count-1].Text)) words.RemoveAt(words.Count-1);
            string name=Compact(words), digits=string.Concat(name.Where(char.IsDigit));
            var none=new Hits {Peers=Array.Empty<FleetPeer>()};
            if (name.Length<2 || name.Length>128 || words.All(word=>Common.Contains(word.Text))) return none;
            int Match(string alias) {
                if (alias==name) return 3000;
                if (name.Length>=(digits.Length>0 ? 3 : 4) && alias.StartsWith(name,StringComparison.Ordinal)) return 2000;
                int allowed=name.Length>=8 ? 2 : name.Length>=5 ? 1 : 0;
                // A B60 is not a misheard B70.
                if (allowed==0 || alias[0]!=name[0] || Math.Abs(alias.Length-name.Length)>allowed ||
                    string.Concat(alias.Where(char.IsDigit))!=digits) return 0;
                int distance=Distance(alias,name);
                return distance<=allowed ? 500-distance*100 : 0;
            }
            var scored=(roster.Peers ?? Array.Empty<FleetPeer>()).Concat(new[]{roster.Self}).Where(peer=>peer!=null).Select(peer=>new {peer,
                score=Aliases(peer).Select(alias=>new {alias,match=Match(alias.Key)}).Where(item=>item.match>0)
                    .Select(item=>item.match+item.alias.Value).DefaultIfEmpty().Max()}).Where(item=>item.score>0).ToArray();
            if (scored.Length==0) return none;
            int best=scored.Max(item=>item.score);
            return new Hits {Score=best,Peers=scored.Where(item=>item.score==best).Select(item=>item.peer).ToArray()};
        }

        static int Distance(string a,string b)
        {
            var row=Enumerable.Range(0,b.Length+1).ToArray();
            for (int i=1;i<=a.Length;i++) {
                int corner=row[0];
                row[0]=i;
                for (int j=1;j<=b.Length;j++) {
                    int above=row[j];
                    row[j]=Math.Min(Math.Min(above,row[j-1])+1,corner+(a[i-1]==b[j-1] ? 0 : 1));
                    corner=above;
                }
            }
            return row[b.Length];
        }

        static string Join(IEnumerable<string> items,string word)
        {
            var list=items.ToArray();
            return list.Length<2 ? string.Concat(list) : string.Join(", ",list.Take(list.Length-1))+" "+word+" "+list[list.Length-1];
        }
        static string Name(FleetPeer peer) => peer.Role=="dashboard" ? "a browser dashboard" : Name(peer.Name);
        static string Name(string name)
        {
            string text=Clean(Regex.Replace(name ?? "",@"\([^()]*\)","").Replace('_',' '),48).TrimEnd('.');
            return text.Any(char.IsLetterOrDigit) ? text : "a peer";
        }
        static string NotLive(FleetRoster roster) => roster.State=="stale" ?
            "The fleet session has stopped responding." : "The fleet session isn't running.";
        static string Sentence(string text) => text.Length==0 || ".!?\u2026".IndexOf(text[text.Length-1])>=0 ? text : text+".";
        static string Activity(FleetPeer peer) => Clean(peer.Work!=null && !peer.Expired && !string.IsNullOrWhiteSpace(peer.Work.Task) ?
            peer.Work.Task : peer.Expired ? "" : peer.Detail,120);

        static string Summary(FleetRoster roster)
        {
            if (!roster.Live) return NotLive(roster);
            var agents=(roster.Peers ?? Array.Empty<FleetPeer>()).Where(peer=>peer!=null && peer.Online && peer.Role!="dashboard").ToArray();
            if (agents.Length==0) return "No other agents are online.";
            var parts=new List<string> {agents.Length+(agents.Length==1 ? " agent online." : " agents online.")};
            foreach (var peer in agents.Take(6)) {
                string activity=Activity(peer);
                parts.Add(Sentence(Name(peer)+" is "+Clean(peer.Status,40).TrimEnd('.')+(activity.Length>0 ? ": "+activity : "")));
            }
            if (agents.Length>6) parts.Add("And "+(agents.Length-6)+" more.");
            return string.Join(" ",parts);
        }

        static string Describe(FleetPeer peer,FleetRoster roster)
        {
            var parts=new List<string>();
            if (!roster.Live) parts.Add(NotLive(roster)+" This is the last report.");
            string state=Clean(peer.Status,40).TrimEnd('.');
            parts.Add(Name(peer)+" is "+(peer.Online || !roster.Live ? state : "offline")+".");
            var work=peer.Work;
            string task=Clean(string.IsNullOrWhiteSpace(work?.Task) ? peer.Detail : work.Task,240);
            if (peer.Expired) parts.Add("Their last work report is out of date.");
            if (task.Length>0) parts.Add(Sentence((peer.Expired || !peer.Online ? "Last task: " : "Task: ")+task));
            if (work!=null) {
                string repo=Clean(work.Repo,80), branch=Clean(work.Branch,80);
                if (repo.Length+branch.Length>0)
                    parts.Add(Sentence(repo.Length==0 ? "Branch "+branch : "Repo "+repo+(branch.Length>0 ? ", branch "+branch : "")));
                void Add(string label,string value) { value=Clean(value,80); if (value.Length>0) parts.Add(Sentence(label+value)); }
                Add("Lane ",work.Lane);
                Add("GPU ",work.Gpu);
                Add("Host busy with ",work.HostBusy);
                if (work.Owns!=null && work.Owns.Length>0)
                    parts.Add("Owns "+Join(work.Owns.Take(3).Select(Leaf).Concat(work.Owns.Length>3 ? new[]{(work.Owns.Length-3)+" more"} : new string[0]),"and")+".");
            }
            return string.Join(" ",parts);
        }

        static string Conflicts(FleetRoster roster)
        {
            if (!roster.Live) return NotLive(roster)+" I can't check for conflicts.";
            var conflicts=roster.Conflicts ?? Array.Empty<FleetConflict>();
            if (conflicts.Length==0) return "No path conflicts across active peers.";
            string Who(string id) => Name((roster.Peers ?? Array.Empty<FleetPeer>()).Concat(new[]{roster.Self}).FirstOrDefault(peer=>peer!=null && peer.Id==id)?.Name ?? id);
            var parts=new List<string> {conflicts.Length+(conflicts.Length==1 ? " path conflict." : " path conflicts.")};
            foreach (var item in conflicts.Take(3)) {
                // Overlapping claims can be a folder and a file inside it. Name the narrower one.
                string path=Leaf(item.PathA.Length>=item.PathB.Length ? item.PathA : item.PathB);
                string repo=item.Repo==null ? "" : " in "+Clean(item.Repo,60).TrimEnd('.');
                parts.Add(item.Kind=="owns_overlap" ? Who(item.PeerA)+" and "+Who(item.PeerB)+" both own "+path+repo+"." :
                    Who(item.PeerA)+" owns "+path+repo+", but "+Who(item.PeerB)+" has changed it.");
            }
            if (conflicts.Length>3) parts.Add("And "+(conflicts.Length-3)+" more.");
            return string.Join(" ",parts);
        }

        static string Leaf(string path)
        {
            string trimmed=path.Trim().TrimEnd('/','\\');
            string leaf=Clean(trimmed.Substring(trimmed.LastIndexOfAny(new[]{'/','\\'})+1),60);
            return leaf.Length>0 ? leaf : "the whole folder";
        }

        internal static string SummarizeInbox(FleetMessage[] messages,FleetRoster roster)
        {
            string selfId=roster?.Self?.Id;
            var items=(messages ?? Array.Empty<FleetMessage>())
                .Where(m=>m!=null && !m.Notice && (selfId==null || !string.Equals(m.From,selfId,StringComparison.Ordinal)))
                .Select(m=>FormatForSpeech(m))
                .Where(s=>!string.IsNullOrWhiteSpace(s))
                .ToArray();
            string prefix=roster!=null && !roster.Live ? NotLive(roster)+" " : "";
            if (items.Length==0) return prefix+"No unread fleet messages.";
            var parts=new List<string> { prefix+items.Length+(items.Length==1 ? " unread fleet message." : " unread fleet messages.") };
            const int maxShown=4;
            int start=Math.Max(0,items.Length-maxShown);
            for (int i=start;i<items.Length;i++) {
                string line=items[i];
                if (line.Length>180) {
                    int cut=line.LastIndexOf(' ',179);
                    line=line.Substring(0,cut>40 ? cut : 179).TrimEnd(',',';',':',' ')+"\u2026";
                }
                parts.Add(Sentence(line));
            }
            if (start>0) parts.Add("And "+start+(start==1 ? " earlier message." : " earlier messages."));
            return string.Join(" ",parts);
        }

        // Empty when there is nothing worth interrupting someone for.
        internal static string FormatForSpeech(FleetMessage message)
        {
            if (message==null || message.Notice) return "";
            string name=Name(message.FromName), text=Clean(message.Text,400);
            string With(string lead,string empty) => text.Length>0 ? lead+Sentence(text) : empty;
            switch (message.Kind) {
                case "chat": case "dm": return With(name+" says: ","");
                case "handoff": return With(name+" handed off a task: ","");
                case "command_response":
                    return message.Ok==false ? With(name+" reported an error: ",name+" reported an error.") :
                        With(name+" replied: ",name+" finished.");
                case "file_received": return name+" sent "+(text.Length>0 ? "a file, "+Sentence(text) : "a file.");
                case "file_receive_failed": return "A file from "+name+" didn't arrive.";
                case "file_send_failed": case "file_delivery_failed": return "A file could not be delivered.";
                default: return "";
            }
        }

        static readonly Regex Url=new Regex(@"\b(?:https?|wss?)://(?:www\.)?([^\s/)>\]""'?#]+)[^\s)>\]""']*",Loose);
        static readonly Regex FilePath=new Regex(@"(?<![\w/\\.])(?:[a-z]:[\\/]+|~[\\/]|\.{0,2}[\\/])?(?:[\w.@+-]+[\\/]+)*[\w.@+-]+[\\/]?",Loose);
        static string SpeakPath(Match match)
        {
            string value=match.Value.TrimEnd('.'), rest=match.Value.Substring(value.Length);
            var parts=value.Split(new[]{'/','\\'},StringSplitOptions.RemoveEmptyEntries);
            // Leave dates, fractions, "and/or" and branch names alone.
            bool rooted=Regex.IsMatch(value,@"\A(?:[a-z]:|~|\.{0,2})[\\/]",Loose);
            if (parts.Length<2 || !rooted && !Regex.IsMatch(value,@"(?:\.[a-z]\w{0,7}|[\\/])\z",Loose)) return match.Value;
            return parts[parts.Length-1]+rest;
        }

        // Peers write Markdown for a screen. Keep only what sounds natural aloud.
        internal static string Clean(string text,int limit)
        {
            if (limit<=0 || string.IsNullOrWhiteSpace(text)) return "";
            if (text.Length>8000) text=text.Substring(0,8000);
            text=Regex.Replace(text.Replace("\r",""),@"```[^\n]*\n.*?(?:```|\z)"," (code block)\n",RegexOptions.Singleline);
            text=Regex.Replace(text,@"!?\[([^\[\]\n]*)\]\([^()\s]*\)","$1");
            text=Url.Replace(text,match=>{
                string end=Regex.Match(match.Value,@"[.,;:!?]+\z").Value;
                return "a link to "+match.Groups[1].Value.TrimEnd('.',',',';',':','!')+end;
            });
            text=Regex.Replace(text,@"</?[a-z][^<>\n]{0,200}>","",Loose).Replace("`","");
            text=FilePath.Replace(text,SpeakPath);
            text=Regex.Replace(text,@"\b(?=[0-9a-f]*[0-9])(?=[0-9a-f]*[a-f])([0-9a-f]{7})[0-9a-f]{5,57}\b","$1",Loose);
            text=Regex.Replace(text,@"\*\*|__|~~|(?<!\w)[*_](?=\w)|(?<=[\w.!?])[*_](?!\w)","");
            text=Regex.Replace(text,@"(?<=\w)_(?=\w)"," ");
            var lines=new List<string>();
            foreach (var raw in text.Split('\n')) {
                string line=Regex.Replace(raw.Trim(),@"\A(?:#{1,6}|>+|[-*+\u2022]|[0-9]{1,3}[.)])\s+","");
                if (line.StartsWith("|",StringComparison.Ordinal))
                    line=string.Join(", ",line.Split('|').Select(cell=>cell.Trim()).Where(cell=>cell.Length>0));
                if (line.Trim(' ',',','-',':','=','*','_','#','>').Length==0) continue;
                lines.Add(line);
            }
            for (int i=0;i<lines.Count-1;i++)
                if (!Regex.IsMatch(lines[i],@"[.!?:;,\u2026]\z")) lines[i]+=".";
            // Emoji and control characters have no useful pronunciation.
            text=Regex.Replace(string.Join(" ",lines),@"[\p{Cs}\p{So}\p{Cc}\p{Cf}\uFE0F]"," ");
            text=Regex.Replace(text,@"\s+"," ").Trim();
            if (text.Length<=limit) return text;
            int cut=text.LastIndexOfAny(new[]{'.','!','?'},limit-1);
            if (cut>=limit/2 && text[cut+1]==' ') return text.Substring(0,cut+1);
            cut=text.LastIndexOf(' ',limit-1);
            return text.Substring(0,cut>0 ? cut : limit-1).TrimEnd(',',';',':',' ')+"\u2026";
        }
    }
}
