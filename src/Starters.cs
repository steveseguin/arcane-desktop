using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // Small offline starters work even before the first model download.
    // Store just the editable settings in the page itself.
    internal sealed class Starter
    {
        const string Marker = "<script type=\"application/json\" id=\"project\">";
        internal const string Game = "Make a game where I catch stars.";
        internal const string Tray = "Make a 3D printable tray, 90 x 60 x 20 mm.";
        internal static string Calendar => "Make a calendar for " + DateTime.Today.ToString("MMMM yyyy",CultureInfo.InvariantCulture) + ".";
        public string kind {get;set;}
        public int year {get;set;}
        public int month {get;set;}
        public int width {get;set;} = 90;
        public int depth {get;set;} = 60;
        public int height {get;set;} = 20;
        public int speed {get;set;} = 1;
        public string color {get;set;} = "purple";
        public string[] notes {get;set;}

        internal string Title => kind == "game" ? "Star Catcher" : kind == "tray" ? "Desk tray" :
            new DateTime(year,month,1).ToString("MMMM yyyy",CultureInfo.InvariantCulture);
        internal string Hint => kind == "game" ? "Catch the stars before time runs out. Try “make it faster” or “make it blue”." :
            kind == "tray" ? "Rotate the tray and save an STL for your slicer. Try “make it 120 x 75 x 30 mm”." :
            "Click a day to add plans or tell me “add piano on the 12th”. Then print or save a copy.";
        internal string Updated => kind == "game" ? "Try the " + color + " version at " +
            (speed == 1 ? "normal" : speed == 2 ? "fast" : "top") + " speed." :
            kind == "tray" ? "Your " + color + " tray is now " + width + " × " + depth + " × " + height + " mm." :
            "Your calendar for " + Title + " is ready to print.";

        internal static Starter Read(Creations files,string relative)
        {
            if (relative == null || !relative.EndsWith(".html",StringComparison.OrdinalIgnoreCase)) return null;
            return Decode(Encoding.UTF8.GetString(files.Read(relative,1024*1024)));
        }

        internal static Starter Decode(string page)
        {
            int start = page.IndexOf(Marker,StringComparison.Ordinal);
            if (start < 0) return null;
            start += Marker.Length;
            int end = page.IndexOf("</script>",start,StringComparison.Ordinal);
            if (end < start || end-start > 32768) return null;
            var item = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Starter>(page.Substring(start,end-start));
            // Calendar downloads from Desktop 0.5 omitted the project kind.
            if (item!=null && item.kind==null && item.notes!=null) item.kind="calendar";
            if (item == null || !item.Valid() || item.notes != null && Array.Exists(item.notes,n=>n?.Length > 800)) return null;
            return item;
        }

        bool Valid() => (kind == "game" || kind == "tray" || kind == "calendar") &&
            width >= 15 && width <= 300 && depth >= 15 && depth <= 300 && height >= 5 && height <= 150 &&
            speed >= 1 && speed <= 3 && year >= 100 && year <= 9999 && month >= 1 && month <= 12 &&
            Regex.IsMatch(color ?? "",@"^(purple|blue|green|pink|orange|red)$") && (notes == null || notes.Length == 31);

        internal string Save(Creations files,string folder)
        {
            if (!Valid()) throw new IOException("Use a width and depth of 15–300 mm and height of 5–150 mm.");
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(kind + ".html"))) {
                string data = Json.Write(this).Replace("<",@"\u003c");
                if (data.Length > 32768) throw new IOException("Shorten a few entries before saving this calendar.");
                string page = reader.ReadToEnd().Replace("<!--project-->",Marker + data + "</script>");
                return files.Save(folder,Title,".html",Encoding.UTF8.GetBytes(page));
            }
        }

        internal static bool IsChange(string prompt) => Regex.IsMatch(prompt,@"^(?:(?:make it|resize to|change the colou?r to) )?(?:next month|previous month|faster|slower|easier|harder|purple|blue|green|pink|orange|red|\d+ ?[x×].*)[.!?]?$",RegexOptions.IgnoreCase);

        internal static Starter Match(string prompt,Func<Starter> previous)
        {
            if (prompt.Length > 140) return null;
            string s = prompt.Trim().TrimEnd('.','!','?').ToLowerInvariant();
            s = Regex.Replace(s,@"^(?:(?:can|could|would) you )?(?:please )?","");
            string topic = s.StartsWith("plan ",StringComparison.Ordinal) ? "calendar for " + s.Substring(5) :
                Regex.Replace(s,@"^(?:make|build|create|design) (?:me )?(?:a |an |my )?","");
            var now = DateTime.Today;
            var item = new Starter { year=now.Year, month=now.Month };
            const string size = @"([0-9]{1,3})\s*(?:x|×|by)\s*([0-9]{1,3})\s*(?:x|×|by)\s*([0-9]{1,3})(?: ?mm)?";
            if (topic != s) {
                if (Regex.IsMatch(topic,@"^(?:(?:simple|little|fun) )?(?:(?:star catching |star-catching )?game(?: where i catch stars)?|star catcher)$")) {
                    item.kind = "game";
                    return item;
                }
                var cal = Regex.Match(topic,@"^(?:(?:monthly|family|printable) )?calendar(?: for (.+))?$");
                if (cal.Success) {
                    string when = cal.Groups[1].Value;
                    if (when == "next month") now = now.AddMonths(1);
                    else if (when != "" && when != "this month" && !DateTime.TryParseExact(when,
                        new[] {"MMMM yyyy","MMM yyyy","MMMM","MMM"},CultureInfo.InvariantCulture,DateTimeStyles.None,out now)) return null;
                    item.kind = "calendar";
                    item.year = now.Year;
                    item.month = now.Month;
                    return item;
                }
                var tray = Regex.Match(topic,@"^(?:3d )?(?:printable )?(?:desk )?tray(?:,? " + size + ")?$");
                if (tray.Success) {
                    item.kind = "tray";
                    if (tray.Groups[1].Success) item.Resize(tray);
                    return item;
                }
            }
            var plan = Regex.Match(prompt.Trim(),@"^(?:please )?(?:add|schedule|put) (.{1,90}?) (?:to|on|for) (?:the )?(?:([a-z]+) )?([0-9]{1,2})(?:st|nd|rd|th)?(?:,? ([0-9]{4}))?(?: (?:at )?([0-9]{1,2}(?::[0-9]{2})?\s*(?:am|pm)?))?[.!]?$",RegexOptions.IgnoreCase);
            if (plan.Success) {
                item = previous();
                if (item?.kind != "calendar") return null;
                var date = new DateTime(item.year,item.month,1);
                if (plan.Groups[2].Success && !string.Equals(plan.Groups[2].Value,date.ToString("MMMM",CultureInfo.InvariantCulture),StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(plan.Groups[2].Value,date.ToString("MMM",CultureInfo.InvariantCulture),StringComparison.OrdinalIgnoreCase)
                    || plan.Groups[4].Success && int.Parse(plan.Groups[4].Value)!=item.year)
                    throw new IOException("You're editing " + item.Title + ". Choose the matching calendar first.");
                int day = int.Parse(plan.Groups[3].Value);
                if (day < 1 || day > DateTime.DaysInMonth(item.year,item.month)) throw new IOException("That day isn't in " + item.Title + ".");
                if (item.notes == null) item.notes = new string[31];
                string entry = plan.Groups[1].Value + (plan.Groups[5].Success ? " at " + plan.Groups[5].Value.Trim() : "");
                if (!string.IsNullOrWhiteSpace(item.notes[day-1])) entry = item.notes[day-1] + "\n" + entry;
                if (entry.Length > 800) throw new IOException("That day is full. Open your calendar to edit the plans.");
                item.notes[day-1] = entry;
                return item;
            }
            var change = Regex.Replace(s,@"^(?:make it |change (?:the )?colou?r to |resize (?:it )?to )","");
            var dims = Regex.Match(change,"^" + size + "$");
            if (!dims.Success && !Regex.IsMatch(change,@"^(?:next month|previous month|faster|slower|easier|harder|purple|blue|green|pink|orange|red)$")) return null;
            item = previous();
            if (item == null) return null;
            if (dims.Success && item.kind == "tray") item.Resize(dims);
            else if (change.EndsWith("month") && item.kind == "calendar") {
                var date = new DateTime(item.year,item.month,1).AddMonths(change == "next month" ? 1 : -1);
                item.year = date.Year;
                item.month = date.Month;
                item.notes = null;
            } else if (Regex.IsMatch(change,@"^(faster|slower|harder|easier)$") && item.kind == "game") {
                int speed = item.speed + (change == "faster" || change == "harder" ? 1 : -1);
                if (speed < 1 || speed > 3) throw new IOException("The game is already at that speed limit.");
                item.speed = speed;
            } else if (Regex.IsMatch(change,@"^(purple|blue|green|pink|orange|red)$")) item.color = change;
            else return null;
            return item;
        }

        void Resize(Match dimensions)
        {
            width = int.Parse(dimensions.Groups[1].Value);
            depth = int.Parse(dimensions.Groups[2].Value);
            height = int.Parse(dimensions.Groups[3].Value);
        }
    }
}
