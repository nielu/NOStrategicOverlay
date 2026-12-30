using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NOStrategicOverlay.Core
{
    /// <summary>
    /// The board as text, one page to a reply. A page is "nso1|revision|page|pages|stance|tasks" and then a
    /// line for each task, ending in '|'. The other replies are "nso1|revision|=" (unchanged),
    /// "nso1|revision|new" (the pages asked for are gone), "nso1|revision|ok" and "nso1|!|code". The number
    /// after "nso" is the version.
    /// </summary>
    internal static class BoardWire
    {
        public const int Version = 1;
        public const string Prefix = "nso";
        /// <summary>A reply is under this many UTF-8 bytes.</summary>
        private const int PageBytes = 1200;
        /// <summary>Room for the first line.</summary>
        private const int HeaderBytes = 48;
        private const int NameBytes = 96;
        private const int IdBytes = 128;
        private const int Fields = 15;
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

        public static List<string> Pages(BoardView view)
        {
            var pages = new List<List<string>> { new List<string>() };
            var bytes = HeaderBytes;
            foreach (var task in view.Tasks)
            {
                var line = Line(task);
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
                Text(task.Claims), task.Mine ? "1" : "0", Escape(Cut(task.Name, NameBytes)),
                Escape(Cut(task.TargetId, IdBytes))
            }) + "|";
        }

        /// <summary>One page as read back.</summary>
        internal class Page
        {
            public int Revision;
            public int Number;
            public int Count;
            public Stance Stance;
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
            int tasks;
            if (head.Length != 6 || head[0] != Prefix + Version || !Number(head[1], out read.Revision)
                || !Number(head[2], out read.Number) || !Number(head[3], out read.Count)
                || !Named(head[4], out read.Stance) || !Number(head[5], out tasks) || read.Count < 1
                || read.Count > MostPages || read.Number >= read.Count || tasks != lines.Length - 1)
                return false;
            for (var i = 1; i < lines.Length; i++)
            {
                TaskView task;
                if (!TryRead(lines[i], out task))
                    return false;
                read.Tasks.Add(task);
            }
            page = read;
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
                || (f[12] != "0" && f[12] != "1"))
                return false;
            read.Position = new MapPoint(x, z);
            read.Mine = f[12] == "1";
            read.Name = Unescape(f[13]);
            read.TargetId = Unescape(f[14]);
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

    /// <summary>The host's end: "state [revision] [page]", "claim id" and "unclaim id".</summary>
    public static class BoardCommands
    {
        /// <summary>The longest the game lets through.</summary>
        private const int LongestArgs = 256;

        /// <param name="board">The sender's own side's, or null if there is none.</param>
        /// <param name="player">Who the game says sent it.</param>
        public static BoardReply Execute(TaskBoard board, string player, string args, float now)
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
                    return State(board, player, words);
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

        private static BoardReply State(TaskBoard board, string player, string[] words)
        {
            var known = 0;
            var page = 0;
            if (words.Length > 3 || (words.Length > 1 && !BoardWire.Number(words[1], out known))
                || (words.Length > 2 && !BoardWire.Number(words[2], out page)))
                return Error("args");
            List<string> pages;
            // The later pages of what page 0 was cut from, however the board has moved on.
            if (page > 0)
            {
                return Ok(board.Snapshots.TryGetValue(player, out pages) && page < pages.Count
                    ? pages[page] : BoardWire.Changed(board.Revision));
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
        VersionMismatch
    }

    /// <summary>The client's end: the last whole board, and what to ask for next.</summary>
    public class BoardClient
    {
        private BoardView pending;
        private int nextPage;

        /// <summary>The last whole board, or null.</summary>
        public BoardView View { get; private set; }

        /// <summary>The arguments of the command to send.</summary>
        public string NextArgs
        {
            get
            {
                return "state " + (View == null ? 0 : View.Revision).ToString(CultureInfo.InvariantCulture)
                    + " " + nextPage.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <summary>For another mission or side.</summary>
        public void Reset()
        {
            View = null;
            Abandon();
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

            BoardWire.Page page;
            if (!BoardWire.TryRead(reply, out page) || page.Number != nextPage
                || (pending != null && page.Revision != pending.Revision))
                return PollResult.Invalid;
            pending = pending ?? new BoardView { Revision = page.Revision, Stance = page.Stance };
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
