using System;
using System.Collections.Generic;
using System.Linq;

namespace NOStrategicOverlay.Core
{
    /// <summary>What units can do, not how many there are.</summary>
    public struct Strength
    {
        public float AntiArmour;
        public float AntiAir;
        public float Capture;

        public Strength(float antiArmour, float antiAir, float capture)
        {
            AntiArmour = antiArmour;
            AntiAir = antiAir;
            Capture = capture;
        }

        /// <summary>
        /// The anti-air rating from which a type is air defence. Below it are the guns of tanks and IFVs.
        /// </summary>
        private const float AirDefenceRating = 0.5f;

        /// <summary>
        /// A unit type's strength. Radars and tractors are rated anti-air by the game but cannot shoot, so
        /// anti-air counts only with a weapon that reaches aircraft, and only for air defence.
        /// </summary>
        public static Strength Of(float antiSurface, float antiAir, float antiAirRange, float capture)
        {
            return new Strength(antiSurface, antiAirRange > 0f && antiAir >= AirDefenceRating ? antiAir : 0f, capture);
        }

        public static Strength operator +(Strength a, Strength b)
        {
            return new Strength(a.AntiArmour + b.AntiArmour, a.AntiAir + b.AntiAir, a.Capture + b.Capture);
        }

        public static Strength operator *(Strength a, float by)
        {
            return new Strength(a.AntiArmour * by, a.AntiAir * by, a.Capture * by);
        }

        /// <summary>Can shoot at something, ground or air.</summary>
        public bool Fights { get { return AntiArmour > 0f || AntiAir > 0f; } }
    }

    /// <summary>
    /// Artillery, missile launchers included, is a ground vehicle but not front-line strength.
    /// </summary>
    public enum UnitClass { Vehicle, Ship, Building, Aircraft, Artillery }

    /// <summary>An enemy unit as a side last saw it.</summary>
    public class Contact
    {
        /// <summary>The unit's name in the mission, as goals and sites use it, or else its number.</summary>
        public string Id;
        public UnitClass Class;
        public Strength Strength;
        public MapPoint Position;
        /// <summary>Metres the type's weapons reach ground units and aircraft, 0 for none.</summary>
        public float GroundRange;
        public float AirRange;
        /// <summary>It has a radar, so it can be jammed.</summary>
        public bool Radar;
        /// <summary>A depot, an ammunition dump or a supply truck.</summary>
        public bool Supply;
        /// <summary>Seconds, on the clock of the reading.</summary>
        public float LastSeen;
        /// <summary>Looked for where it was and not found; set by SideMemory until it is seen again.</summary>
        public bool Disproved;
        public bool Static { get { return Class == UnitClass.Building; } }
    }

    public class OwnUnit
    {
        public string Id;
        public UnitClass Class;
        public Strength Strength;
        public MapPoint Position;
        /// <summary>On road, metres a second; 0 for what does not drive.</summary>
        public float TopSpeed;
        /// <summary>A depot, an ammunition dump or a supply truck.</summary>
        public bool Supply;
    }

    /// <summary>What one side has at one moment: its tracking database and its own units.</summary>
    public class SideReading
    {
        /// <summary>The whole database: a contact that is not here any more has been destroyed.</summary>
        public List<Contact> Contacts = new List<Contact>();
        public List<OwnUnit> Units = new List<OwnUnit>();
        /// <summary>Where enemy aircraft have lately been seen; they take no part in the ground picture.</summary>
        public List<MapPoint> Aircraft = new List<MapPoint>();
    }

    public class IntelOptions
    {
        /// <summary>A site counts as looked at when an own unit has been this close (metres).</summary>
        public float LookRange = 4000f;
        /// <summary>Contacts this close to a site are at it, or within its own radius if larger (metres).</summary>
        public float SiteRadius = 2000f;
        public float MobileHalfLife = 180f;
        public float StaticHalfLife = 1800f;
        /// <summary>
        /// Seconds unseen after which a mobile contact is disproved by an own unit coming within half the
        /// look range of where it was.
        /// </summary>
        public float DisproveAfter = 120f;
    }

    /// <summary>
    /// SeenEmpty is the only state in which a site may be taken for undefended: looked at, and nothing
    /// that fights known there.
    /// </summary>
    public enum SiteKnowledge { NeverScouted, SeenEmpty, Seen }

    public struct SiteReport
    {
        public SiteKnowledge State;
        /// <summary>How fresh the knowledge is; unused if never scouted.</summary>
        public float Time;
        /// <summary>
        /// At some time an own unit has been near enough to see it, or two buildings there were sighted at once.
        /// </summary>
        public bool Looked;
        /// <summary>Contacts known there, those that do not fight included.</summary>
        public int Contacts;
        /// <summary>Everything known to be there but artillery, however old.</summary>
        public Strength Forces;
        /// <summary>The same, each contact counted by its confidence.</summary>
        public Strength Weighted;
        /// <summary>Of the freshest contact that fights, 0 to 1.</summary>
        public float Confidence;
    }

    /// <summary>What one side knows about the other. One per side and mission.</summary>
    public class SideMemory
    {
        private readonly Dictionary<string, Contact> contacts = new Dictionary<string, Contact>();
        /// <summary>When each site was last looked at.</summary>
        private readonly Dictionary<string, float> looked = new Dictionary<string, float>();
        /// <summary>LastSeen of each contact when it was disproved.</summary>
        private readonly Dictionary<string, float> disproved = new Dictionary<string, float>();

        /// <summary>Of the last reading, or null before the first.</summary>
        private float? updated;

        public IEnumerable<Contact> Contacts { get { return contacts.Values; } }

        public void Update(float now, SideReading reading, IEnumerable<MissionSite> sites, IntelOptions options)
        {
            var previous = updated;
            updated = now;
            contacts.Clear();
            foreach (var contact in reading.Contacts.Where(c => c.Id != null))
            {
                contacts[contact.Id] = contact;
                contact.Disproved = IsDisproved(contact, now, reading, options);
            }

            foreach (var site in sites.Where(s => s.Id != null))
            {
                if (Observed(site.Position, options.LookRange, reading)
                    || (previous.HasValue && SightedTwice(site, previous.Value, options)))
                    looked[site.Id] = now;
            }
        }

        /// <summary>
        /// Two buildings at the site sighted since then, by whatever detected them: a recon missile, say. One
        /// alone may be a chance sighting from far off, and vehicles may only be passing.
        /// </summary>
        private bool SightedTwice(MissionSite site, float since, IntelOptions options)
        {
            var radius = RadiusOf(site, options);
            return contacts.Values.Count(c => c.Static && !c.Disproved && c.LastSeen > since && Sane.Contact(c)
                && Within(c.Position, site.Position, radius)) >= 2;
        }

        private static float RadiusOf(MissionSite site, IntelOptions options)
        {
            return Sane.Number(site.Radius) ? Math.Max(options.SiteRadius, site.Radius) : options.SiteRadius;
        }

        private bool IsDisproved(Contact contact, float now, SideReading reading, IntelOptions options)
        {
            float lastSeen;
            if (disproved.TryGetValue(contact.Id, out lastSeen) && contact.LastSeen <= lastSeen)
                return true;
            if (contact.Static || now - contact.LastSeen < options.DisproveAfter
                || !Observed(contact.Position, options.LookRange / 2f, reading))
                return false;
            disproved[contact.Id] = contact.LastSeen;
            return true;
        }

        /// <summary>Buildings do not count: only what can go and look.</summary>
        private static bool Observed(MapPoint position, float range, SideReading reading)
        {
            foreach (var unit in reading.Units)
            {
                if (unit.Class != UnitClass.Building && Within(unit.Position, position, range))
                    return true;
            }
            return false;
        }

        /// <summary>Whether the contact was seen lately enough for its place to be known.</summary>
        public bool Sees(string id, float now, IntelOptions options)
        {
            Contact contact;
            return contacts.TryGetValue(id, out contact) && !contact.Disproved
                && Confidence(contact, now, options) >= 0.5f;
        }

        /// <summary>When the site was last looked at, or null if never.</summary>
        public float? LookedAt(string siteId)
        {
            float time;
            return looked.TryGetValue(siteId, out time) ? time : (float?)null;
        }

        public static float Confidence(Contact contact, float now, IntelOptions options)
        {
            var halfLife = contact.Static ? options.StaticHalfLife : options.MobileHalfLife;
            return (float)Math.Pow(0.5, Math.Max(0f, now - contact.LastSeen) / halfLife);
        }

        public SiteReport Report(MissionSite site, float now, IntelOptions options)
        {
            var report = new SiteReport();
            float time;
            report.Looked = looked.TryGetValue(site.Id, out time);
            if (report.Looked)
            {
                report.State = SiteKnowledge.SeenEmpty;
                report.Time = time;
            }
            var radius = RadiusOf(site, options);
            foreach (var contact in contacts.Values)
            {
                if (contact.Disproved || !Sane.Contact(contact) || !Within(contact.Position, site.Position, radius))
                    continue;
                report.Contacts++;
                if (contact.Class == UnitClass.Artillery)
                    continue;
                var confidence = Confidence(contact, now, options);
                report.Forces += contact.Strength;
                report.Weighted += contact.Strength * confidence;
                if (!contact.Strength.Fights)
                    continue;
                report.State = SiteKnowledge.Seen;
                report.Time = Math.Max(report.Time, contact.LastSeen);
                report.Confidence = Math.Max(report.Confidence, confidence);
            }
            return report;
        }

        private static bool Within(MapPoint a, MapPoint b, float range)
        {
            var x = a.X - b.X;
            var z = a.Z - b.Z;
            return x * x + z * z <= range * range;
        }
    }
}
