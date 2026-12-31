using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// The board as text, one page to a reply. A page is "nso4|revision|page|pages|stance|lines" and then its
    /// lines, each ending in '|': first the commander's brief, if there is one ("B|personality|steps|", then
    /// "I" the intent, "N" each thing under way and "X" the next), then a line for each task. The other
    /// replies are "nso4|revision|=" (unchanged),
    /// "nso4|revision|new" (the pages asked for are gone), "nso4|revision|ok", "nso4|!|code" and
    /// "nso4|revision|paid" with a line for each of the sender's payments, which comes before the board.
    /// The number after "nso" is the version.
    /// </summary>
    internal static class BoardWire
    {
        public const int Version = 4;
        public const string Prefix = "nso";
        /// <summary>A reply is under this many UTF-8 bytes.</summary>
        private const int PageBytes = 1200;
        /// <summary>Room for the first line.</summary>
        private const int HeaderBytes = 48;
        private const int NameBytes = 96;
        private const int IdBytes = 128;
        private const int Fields = 16;
        private const int PaidFields = 8;
        private const int BriefFields = 9;
        private const int BriefHeadFields = 3;
        /// <summary>No honest reply or board comes near these.</summary>
        private const int LongestReply = 4000;
        private const int MostPages = 64;

        public static string Unchanged(int revision) { return Head(revision) + "="; }
        public static string Changed(int revision) { return Head(revision) + "new"; }
        public static string Done(int revision) { return Head(revision) + "ok"; }
        public static string Error(string code) { return Prefix + Version + "|!|" + code; }

        private static string Head(int revision)
        {
            return Prefix + Version + "|" + Text(revision) + "|";
        }

        /// <summary>As many of the payments as one reply holds; the rest follow once these are received.</summary>
        public static string Paid(int revision, List<PayNotice> notices)
        {
            var reply = new StringBuilder(Head(revision)).Append("paid");
            var bytes = HeaderBytes;
            foreach (var notice in notices)
            {
                var line = string.Join("|", new[]
                {
                    Text(notice.Id), Text((int)notice.Type), Amount(notice.Score), Amount(notice.Money),
                    Metres(notice.Position.X), Metres(notice.Position.Z), Escape(Cut(notice.Name, NameBytes)),
                    Escape(Cut(notice.TargetId, IdBytes))
                }) + "|";
                bytes += Encoding.UTF8.GetByteCount(line) + 1;
                // The first always fits.
                if (bytes >= PageBytes)
                    break;
                reply.Append('\n').Append(line);
            }
            return reply.ToString();
        }

        /// <summary>The lines of a "paid" reply; null unless all of them can be read.</summary>
        public static List<PayNotice> ReadPaid(string reply)
        {
            if (reply.Length > LongestReply)
                return null;
            var lines = reply.Split('\n');
            var notices = new List<PayNotice>();
            for (var i = 1; i < lines.Length; i++)
            {
                var f = lines[i].Split('|');
                var notice = new PayNotice();
                float x, z;
                if (f.Length != PaidFields + 1 || f[PaidFields].Length > 0 || !Number(f[0], out notice.Id)
                    || !Named(f[1], out notice.Type) || !Finite(f[2], out notice.Score)
                    || !Finite(f[3], out notice.Money) || !Finite(f[4], out x) || !Finite(f[5], out z))
                    return null;
                notice.Position = new MapPoint(x, z);
                notice.Name = Unescape(f[6]);
                notice.TargetId = Unescape(f[7]);
                notices.Add(notice);
            }
            return notices.Count == 0 ? null : notices;
        }

        private static string Amount(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        public static List<string> Pages(BoardView view)
        {
            var pages = new List<List<string>> { new List<string>() };
            var bytes = HeaderBytes;
            foreach (var line in BriefLines(view.Brief).Concat(view.Tasks.Select(Line)))
            {
                var length = Encoding.UTF8.GetByteCount(line) + 1;
                if (bytes + length >= PageBytes && pages[pages.Count - 1].Count > 0)
                {
                    pages.Add(new List<string>());
                    bytes = HeaderBytes;
                }
                pages[pages.Count - 1].Add(line);
                bytes += length;
            }
            var replies = new List<string>();
            for (var i = 0; i < pages.Count; i++)
            {
                var reply = new StringBuilder(Head(view.Revision))
                    .Append(Text(i)).Append('|').Append(Text(pages.Count)).Append('|')
                    .Append(Text((int)view.Stance)).Append('|').Append(Text(pages[i].Count));
                foreach (var line in pages[i])
                    reply.Append('\n').Append(line);
                replies.Add(reply.ToString());
            }
            return replies;
        }

        private static string Line(TaskView task)
        {
            return string.Join("|", new[]
            {
                Text(task.Id), Text((int)task.Type), Text((int)task.State), Metres(task.Position.X),
                Metres(task.Position.Z), Text(task.PhaseStep), Text(task.PhaseCount), Text((int)task.Phase),
                Text(task.Assigned), Text(task.Needed), task.Reward.ToString("0.##", CultureInfo.InvariantCulture),
                Text(task.Claims), task.Mine ? "1" : "0", Text(task.Link), Escape(Cut(task.Name, NameBytes)),
                Escape(Cut(task.TargetId, IdBytes))
            }) + "|";
        }

        private static IEnumerable<string> BriefLines(CommanderBrief brief)
        {
            if (brief == null)
                yield break;
            yield return "B|" + Text((int)brief.Personality) + "|"
                + string.Join(",", brief.Steps.Select(p => Text((int)p)).ToArray()) + "|";
            if (brief.Intent != null)
                yield return Line("I", brief.Intent);
            foreach (var line in brief.Now)
                yield return Line("N", line);
            if (brief.Next != null)
                yield return Line("X", brief.Next);
        }

        private static string Line(string tag, BriefLine line)
        {
            return string.Join("|", new[]
            {
                tag, Text((int)line.Kind), Text((int)line.Phase), Text(line.Assigned), Text(line.Needed),
                Metres(line.Position.X), Metres(line.Position.Z), Escape(Cut(line.Name, NameBytes)),
                Escape(Cut(line.TargetId, IdBytes))
            }) + "|";
        }

        /// <summary>One line of a brief as read back: the head of it, or one of its lines.</summary>
        internal class BriefPart
        {
            public CommanderBrief Head;
            public string Tag;
            public BriefLine Line;

            /// <summary>False if it does not fit what has been read before it.</summary>
            public bool AddTo(BoardView view)
            {
                var brief = view.Brief;
                if (Head != null)
                {
                    view.Brief = Head;
                    return brief == null;
                }
                if (brief == null)
                    return false;
                if (Tag == "N")
                {
                    brief.Now.Add(Line);
                    return brief.Now.Count <= CommanderBrief.MaxNow;
                }
                if ((Tag == "I" ? brief.Intent : brief.Next) != null)
                    return false;
                if (Tag == "I")
                    brief.Intent = Line;
                else
                    brief.Next = Line;
                return true;
            }
        }

        /// <summary>One page as read back.</summary>
        internal class Page
        {
            public int Revision;
            public int Number;
            public int Count;
            public Stance Stance;
            public List<BriefPart> Brief = new List<BriefPart>();
            public List<TaskView> Tasks = new List<TaskView>();
        }

        /// <summary>False for anything that is not one whole page.</summary>
        public static bool TryRead(string reply, out Page page)
        {
            page = null;
            if (reply == null || reply.Length > LongestReply)
                return false;
            var lines = reply.Split('\n');
            var head = lines[0].Split('|');
            var read = new Page();
            int count;
            if (head.Length != 6 || head[0] != Prefix + Version || !Number(head[1], out read.Revision)
                || !Number(head[2], out read.Number) || !Number(head[3], out read.Count)
                || !Named(head[4], out read.Stance) || !Number(head[5], out count) || read.Count < 1
                || read.Count > MostPages || read.Number >= read.Count || count != lines.Length - 1)
                return false;
            for (var i = 1; i < lines.Length; i++)
            {
                // A task's line begins with its id, a brief's with a letter.
                if (lines[i].Length > 0 && char.IsLetter(lines[i][0]))
                {
                    BriefPart part;
                    if (!TryRead(lines[i], out part))
                        return false;
                    read.Brief.Add(part);
                    continue;
                }
                TaskView task;
                if (!TryRead(lines[i], out task))
                    return false;
                read.Tasks.Add(task);
            }
            page = read;
            return true;
        }

        private static bool TryRead(string text, out BriefPart part)
        {
            part = null;
            var f = text.Split('|');
            if (f[f.Length - 1].Length > 0)
                return false;
            if (f[0] == "B")
            {
                var head = new CommanderBrief();
                if (f.Length != BriefHeadFields + 1 || !Named(f[1], out head.Personality))
                    return false;
                var steps = f[2].Length == 0 ? new string[0] : f[2].Split(',');
                if (steps.Length > CommanderBrief.MaxSteps)
                    return false;
                foreach (var step in steps)
                {
                    Phase phase;
                    if (!Named(step, out phase))
                        return false;
                    head.Steps.Add(phase);
                }
                part = new BriefPart { Head = head };
                return true;
            }
            var line = new BriefLine();
            float x, z;
            if ((f[0] != "I" && f[0] != "N" && f[0] != "X") || f.Length != BriefFields + 1
                || !Named(f[1], out line.Kind) || !Named(f[2], out line.Phase) || !Number(f[3], out line.Assigned)
                || !Number(f[4], out line.Needed) || !Finite(f[5], out x) || !Finite(f[6], out z))
                return false;
            line.Position = new MapPoint(x, z);
            line.Name = Unescape(f[7]);
            line.TargetId = Unescape(f[8]);
            part = new BriefPart { Tag = f[0], Line = line };
            return true;
        }

        private static bool TryRead(string line, out TaskView task)
        {
            task = null;
            var f = line.Split('|');
            if (f.Length != Fields + 1 || f[Fields].Length > 0)
                return false;
            var read = new TaskView();
            float x, z;
            if (!Number(f[0], out read.Id) || !Named(f[1], out read.Type) || !Named(f[2], out read.State)
                || !Finite(f[3], out x) || !Finite(f[4], out z) || !Number(f[5], out read.PhaseStep)
                || !Number(f[6], out read.PhaseCount) || !Named(f[7], out read.Phase)
                || !Number(f[8], out read.Assigned) || !Number(f[9], out read.Needed)
                || !Finite(f[10], out read.Reward) || !Number(f[11], out read.Claims)
                || (f[12] != "0" && f[12] != "1") || !Number(f[13], out read.Link))
                return false;
            read.Position = new MapPoint(x, z);
            read.Mine = f[12] == "1";
            read.Name = Unescape(f[14]);
            read.TargetId = Unescape(f[15]);
            task = read;
            return true;
        }

        private static string Text(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Metres(float value)
        {
            var whole = Math.Round(value);
            // Also false for what is not a number.
            return whole > -1e9 && whole < 1e9 ? Text((int)whole) : "0";
        }

        /// <summary>Digits only: nothing on the wire is negative but a position.</summary>
        public static bool Number(string text, out int value)
        {
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private static bool Finite(string text, out float value)
        {
            return float.TryParse(
                    text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool Named<T>(string text, out T value) where T : struct
        {
            value = default(T);
            int number;
            if (!Number(text, out number) || !Enum.IsDefined(typeof(T), number))
                return false;
            value = (T)Enum.ToObject(typeof(T), number);
            return true;
        }

        private static string Cut(string text, int bytes)
        {
            text = text ?? "";
            var length = Math.Min(text.Length, bytes);
            while (length > 0 && Encoding.UTF8.GetByteCount(text.Substring(0, length)) > bytes)
                length--;
            // Not between the halves of a pair.
            if (length > 0 && length < text.Length && char.IsHighSurrogate(text[length - 1]))
                length--;
            return text.Substring(0, length);
        }

        private static string Escape(string text)
        {
            return text.Replace("%", "%25").Replace("|", "%7C").Replace("\n", "%0A").Replace("\r", "%0D");
        }

        private static string Unescape(string text)
        {
            return text.Replace("%0D", "\r").Replace("%0A", "\n").Replace("%7C", "|").Replace("%25", "%");
        }
    }

    /// <summary>What the host answers. An error must not count against the sender (cost 0).</summary>
    public struct BoardReply
    {
        public bool Ok;
        public string Message;
    }

    /// <summary>
    /// The host's end: "state [revision] [page] [last payment received]", "claim id" and "unclaim id".
    /// </summary>
    public static class BoardCommands
    {
        /// <summary>The longest the game lets through.</summary>
        private const int LongestArgs = 256;

        /// <param name="board">The sender's own side's, or null if there is none.</param>
        /// <param name="player">Who the game says sent it.</param>
        /// <param name="pay">The payments the host has to tell of, or null.</param>
        public static BoardReply Execute(
            TaskBoard board, string player, string args, float now, PayQueue pay = null)
        {
            if (board == null || string.IsNullOrEmpty(player))
                return Error("off");
            if (args == null || args.Length > LongestArgs)
                return Error("args");
            var words = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                return Error("args");
            switch (words[0])
            {
                case "state":
                    return State(board, player, words, pay);
                case "claim":
                case "unclaim":
                    int id;
                    if (words.Length != 2 || !BoardWire.Number(words[1], out id))
                        return Error("args");
                    var done = words[0] == "claim" ? board.Claim(player, id, now) : board.Unclaim(player, id);
                    return done ? Ok(BoardWire.Done(board.Revision)) : Error("task");
                default:
                    return Error("args");
            }
        }

        private static BoardReply State(TaskBoard board, string player, string[] words, PayQueue pay)
        {
            var known = 0;
            var page = 0;
            var seen = 0;
            if (words.Length > 4 || (words.Length > 1 && !BoardWire.Number(words[1], out known))
                || (words.Length > 2 && !BoardWire.Number(words[2], out page))
                || (words.Length > 3 && !BoardWire.Number(words[3], out seen)))
                return Error("args");
            List<string> pages;
            // The later pages of what page 0 was cut from, however the board has moved on.
            if (page > 0)
            {
                return Ok(board.Snapshots.TryGetValue(player, out pages) && page < pages.Count
                    ? pages[page] : BoardWire.Changed(board.Revision));
            }
            if (pay != null)
            {
                var due = pay.After(player, seen);
                if (due.Count > 0)
                    return Ok(BoardWire.Paid(board.Revision, due));
            }
            // No board has revision 0: a client with none says so.
            if (known == board.Revision)
                return Ok(BoardWire.Unchanged(board.Revision));
            pages = BoardWire.Pages(board.View(player));
            board.Snapshots[player] = pages;
            return Ok(pages[0]);
        }

        private static BoardReply Ok(string message)
        {
            return new BoardReply { Ok = true, Message = message };
        }

        private static BoardReply Error(string code)
        {
            return new BoardReply { Ok = false, Message = BoardWire.Error(code) };
        }
    }

    public enum PollResult
    {
        Unchanged,
        /// <summary>Send NextArgs again now for the rest.</summary>
        More,
        /// <summary>View is new.</summary>
        Updated,
        /// <summary>Unreadable, or a page of another board: poll again next time.</summary>
        Invalid,
        /// <summary>The host no longer has the rest of this board: poll again next time.</summary>
        Changed,
        /// <summary>The host said no.</summary>
        Error,
        /// <summary>The host has another version of the mod.</summary>
        VersionMismatch,
        /// <summary>Payments, to be taken; poll again now.</summary>
        Paid
    }

    /// <summary>The client's end: the last whole board, and what to ask for next.</summary>
    public class BoardClient
    {
        private BoardView pending;
        private int nextPage;
        private int seen;
        private readonly List<PayNotice> paid = new List<PayNotice>();

        /// <summary>The last whole board, or null.</summary>
        public BoardView View { get; private set; }

        /// <summary>The arguments of the command to send.</summary>
        public string NextArgs
        {
            get
            {
                return "state " + (View == null ? 0 : View.Revision).ToString(CultureInfo.InvariantCulture)
                    + " " + nextPage.ToString(CultureInfo.InvariantCulture)
                    + (seen == 0 ? "" : " " + seen.ToString(CultureInfo.InvariantCulture));
            }
        }

        /// <summary>For another mission or side.</summary>
        public void Reset()
        {
            View = null;
            Abandon();
        }

        /// <summary>The payments received since the last call, each only once.</summary>
        public List<PayNotice> TakePaid()
        {
            var taken = new List<PayNotice>(paid);
            paid.Clear();
            return taken;
        }

        /// <summary>For another game or side, whose payments are numbered apart. A Reset keeps them.</summary>
        public void ForgetPaid()
        {
            seen = 0;
            paid.Clear();
        }

        /// <summary>Takes any reply to NextArgs. Never throws.</summary>
        public PollResult Receive(string reply)
        {
            var result = Read(reply);
            if (result != PollResult.More)
                Abandon();
            return result;
        }

        private PollResult Read(string reply)
        {
            if (reply == null)
                return PollResult.Invalid;
            var parts = reply.Split(new[] { '|' }, 3);
            int version, revision;
            if (parts.Length < 2 || !parts[0].StartsWith(BoardWire.Prefix, StringComparison.Ordinal)
                || !BoardWire.Number(parts[0].Substring(BoardWire.Prefix.Length), out version))
                return PollResult.Invalid;
            if (version != BoardWire.Version)
                return PollResult.VersionMismatch;
            if (parts[1] == "!")
                return PollResult.Error;
            if (parts.Length == 3 && parts[2] == "new")
                return PollResult.Changed;
            if (parts.Length == 3 && parts[2] == "=")
            {
                return View != null && BoardWire.Number(parts[1], out revision) && revision == View.Revision
                    ? PollResult.Unchanged : PollResult.Invalid;
            }

            if (parts.Length == 3 && parts[2].StartsWith("paid\n", StringComparison.Ordinal))
            {
                var notices = BoardWire.ReadPaid(reply);
                if (notices == null)
                    return PollResult.Invalid;
                foreach (var notice in notices)
                {
                    if (notice.Id <= seen)
                        continue;
                    seen = notice.Id;
                    paid.Add(notice);
                }
                return PollResult.Paid;
            }

            BoardWire.Page page;
            if (!BoardWire.TryRead(reply, out page) || page.Number != nextPage
                || (pending != null && page.Revision != pending.Revision))
                return PollResult.Invalid;
            pending = pending ?? new BoardView { Revision = page.Revision, Stance = page.Stance };
            if (!page.Brief.All(part => part.AddTo(pending)))
                return PollResult.Invalid;
            pending.Tasks.AddRange(page.Tasks);
            nextPage++;
            if (nextPage < page.Count)
                return PollResult.More;
            View = pending;
            return PollResult.Updated;
        }

        private void Abandon()
        {
            pending = null;
            nextPage = 0;
        }
    }
}
