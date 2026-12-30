using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    public enum Glyph { Wrench, Ammo, Shield, Flag, Objective, Factory, Warhead, Hangar, Buildings }

    /// <summary>Amber, solid red, blue progress, gold progress, teal for the advisor.</summary>
    public enum ChipStyle { Request, Defend, Capture, Objective, Command }

    /// <summary>One request or objective.</summary>
    public class Chip
    {
        public ChipStyle Style;
        public Glyph Icon;
        /// <summary>Left out where the chip is drawn as a pip.</summary>
        public string Word;
        /// <summary>Count or percentage, "" for none.</summary>
        public string Value = "";
        /// <summary>0 to 1, for the styles that fill.</summary>
        public float Progress;
        /// <summary>What the card adds beside it, null for nothing.</summary>
        public string Note;
    }

    public enum TokenKind { Name, Chip, Note, Stat, Next, Warn }

    public class Token
    {
        public TokenKind Kind;
        public string Text;
        /// <summary>Next: the time left.</summary>
        public string Value;
        public Glyph Icon;
        public bool Warn;
        public Chip Chip;
    }

    /// <summary>A tag: the name and requests, then the numbers. Empty means no tag.</summary>
    public class TagModel
    {
        public List<Token> Head = new List<Token>();
        public List<Token> Tail = new List<Token>();
        /// <summary>Chips without their words.</summary>
        public bool Pips;

        public bool Empty { get { return Head.Count == 0 && Tail.Count == 0; } }
    }

    public static class TagContent
    {
        /// <summary>Buildings are listed below this percentage.</summary>
        private const int DamagePercent = 95;

        /// <summary>The game names no factory site or field, so a grid reference tells them apart.</summary>
        public static string DisplayName(SiteKind kind, string name, string grid)
        {
            return kind == SiteKind.Airbase || string.IsNullOrEmpty(grid) ? name : name + " " + grid;
        }

        /// <summary>A display name in capitals, except for the grid reference.</summary>
        public static string Heading(string name, string displayName)
        {
            return displayName.StartsWith(name, System.StringComparison.Ordinal)
                ? name.ToUpperInvariant() + displayName.Substring(name.Length)
                : displayName.ToUpperInvariant();
        }

        /// <summary>
        /// Defend, objectives, rearm, repair, capture. A capture request is never a chip by itself: only a
        /// capture that is under way, and only if no capture objective chip says the same.
        /// </summary>
        public static List<Chip> Chips(SiteLabel label, bool withObjectives)
        {
            var chips = new List<Chip>();
            var defend = Request(label, RequestKind.Defend);
            if (defend != null)
            {
                chips.Add(new Chip
                {
                    Style = ChipStyle.Defend, Icon = Glyph.Shield, Word = "DEFEND",
                    Value = label.Contest != null ? label.Contest.OwnerPercent + "%" : ""
                });
            }
            var captureSaid = false;
            if (withObjectives)
            {
                foreach (var objective in label.Objectives)
                {
                    captureSaid |= objective.Name.StartsWith("Capture", System.StringComparison.OrdinalIgnoreCase);
                    chips.Add(new Chip
                    {
                        Style = ChipStyle.Objective, Icon = Glyph.Objective, Word = objective.Name,
                        Value = objective.Percent.HasValue ? objective.Percent.Value + "%" : "",
                        Progress = (objective.Percent ?? 0) / 100f
                    });
                }
            }
            var rearm = Request(label, RequestKind.Rearm);
            if (rearm != null)
            {
                chips.Add(new Chip
                {
                    Style = ChipStyle.Request, Icon = Glyph.Ammo, Word = "REARM", Value = rearm.Count.ToString(),
                    Note = rearm.Served > 0 ? OnTheWay(rearm.Served) : null
                });
            }
            if (Request(label, RequestKind.Repair) != null)
            {
                chips.Add(new Chip { Style = ChipStyle.Request, Icon = Glyph.Wrench, Word = "REPAIR" });
            }
            if (label.CaptureInProgress && !captureSaid)
            {
                chips.Add(new Chip
                {
                    Style = ChipStyle.Capture, Icon = Glyph.Flag, Word = "CAPTURE",
                    Value = label.Contest.CapturePercent + "%", Progress = label.Contest.CaptureProgress
                });
            }
            chips.AddRange(label.Commands);
            return chips;
        }

        /// <summary>The one-line tag. Far shows pips and the warhead and factory counts.</summary>
        public static TagModel Full(SiteLabel label, DetailLevel level, string name)
        {
            var far = level == DetailLevel.Far;
            var tag = new TagModel { Pips = far };
            if (label.Kind == SiteKind.Airbase || !far)
                tag.Head.Add(new Token { Kind = TokenKind.Name, Text = name });
            foreach (var chip in Chips(label, label.ObjectiveInTag))
            {
                tag.Head.Add(new Token { Kind = TokenKind.Chip, Chip = chip });
                var rearm = chip.Icon == Glyph.Ammo && chip.Style != ChipStyle.Command
                    ? Request(label, RequestKind.Rearm) : null;
                if (!far && rearm != null && rearm.Served > 0)
                    tag.Head.Add(Note(OnTheWay(rearm.Served)));
            }

            if (label.Detailed)
                AddStats(tag.Tail, label, far);
            else if (label.Kind == SiteKind.FactorySite && !far)
                tag.Tail.Add(Stat(Glyph.Factory, label.FactoryCount.ToString(), false));
            return tag;
        }

        /// <summary>
        /// What a tag that is in the way shrinks to: pips, under the name for an airbase that is not zoomed
        /// out. Where the card is the full form, the whole tag.
        /// </summary>
        public static TagModel Folded(SiteLabel label, DetailLevel level, string name)
        {
            if (level == DetailLevel.Near)
                return Full(label, DetailLevel.Regional, name);
            var tag = new TagModel { Pips = true };
            if (label.Kind == SiteKind.Airbase && level != DetailLevel.Far)
                tag.Head.Add(new Token { Kind = TokenKind.Name, Text = name });
            foreach (var chip in Chips(label, label.ObjectiveInTag))
                tag.Head.Add(new Token { Kind = TokenKind.Chip, Chip = chip });
            return tag;
        }

        private static void AddStats(List<Token> stats, SiteLabel label, bool far)
        {
            if (!far && label.Kind == SiteKind.Airbase && label.Health != null && label.Health.Percent < DamagePercent)
                stats.Add(Stat(Glyph.Buildings, label.Health.Percent + "%", true));
            if (!far && label.HangarsUsable < label.HangarsTotal)
                stats.Add(Stat(Glyph.Hangar, label.HangarsUsable + "/" + label.HangarsTotal, true));
            if (label.Warheads.HasValue)
                stats.Add(Stat(Glyph.Warhead, label.Warheads.Value.ToString(), false));

            // Zoomed out, a factory site's marker carries the count.
            if (label.FactoryCount == 0 || (far && label.Kind == SiteKind.FactorySite))
                return;
            stats.Add(Stat(Glyph.Factory, label.FactoryCount.ToString(), false));
            if (far)
                return;
            if (label.Deliveries.Count > 0 && label.Deliveries[0].Products.Count > 0)
            {
                stats.Add(new Token
                {
                    Kind = TokenKind.Next, Text = label.Deliveries[0].Products[0].Product,
                    Value = CardContent.Time(label.Deliveries[0].Seconds)
                });
            }
            var down = label.Destroyed.Sum(d => d.Count);
            if (down > 0)
                stats.Add(new Token { Kind = TokenKind.Warn, Text = down + " destroyed" });
        }

        private static Token Note(string text)
        {
            return new Token { Kind = TokenKind.Note, Text = text };
        }

        private static Token Stat(Glyph icon, string text, bool warn)
        {
            return new Token { Kind = TokenKind.Stat, Icon = icon, Text = text, Warn = warn };
        }

        private static string OnTheWay(int served)
        {
            return served + " on the way";
        }

        private static SiteRequest Request(SiteLabel label, RequestKind kind)
        {
            return label.Requests.FirstOrDefault(r => r.Kind == kind);
        }
    }
}
