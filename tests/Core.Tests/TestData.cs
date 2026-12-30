using System.Collections.Generic;
using System.Linq;
using NOStrategicOverlay.Core;

namespace NOStrategicOverlay.Core.Tests
{
    internal static class TestData
    {
        public static BaseSnapshot Base(string id = "b1", Side side = Side.Friendly, float x = 0, float z = 0)
        {
            return new BaseSnapshot
            {
                Id = id, Name = "Base " + id, Side = side, Position = new MapPoint(x, z),
                Radius = 1000, ControlBalance = 1, Capturable = true
            };
        }

        public static FactoryInfo Factory(string product = "IFV", float progress = 0.47f, float seconds = 432, bool destroyed = false,
            bool repairable = true)
        {
            return new FactoryInfo { Product = product, Progress01 = progress, SecondsLeft = seconds, Destroyed = destroyed, Repairable = repairable };
        }

        public static FactorySnapshot Loose(string id, float x = 0, float z = 0, Side side = Side.Friendly,
            bool known = true, FactoryInfo info = null)
        {
            return new FactorySnapshot
            {
                Id = id, Position = new MapPoint(x, z), Side = side, Known = known, Info = info ?? Factory()
            };
        }

        public static RearmSnapshot Unit(string id, float x = 0, float z = 0, bool served = false)
        {
            return new RearmSnapshot { UnitId = id, Position = new MapPoint(x, z), Served = served };
        }

        public static ObjectiveSnapshot Objective(string id, float x = 0, float z = 0, string name = "Capture airbase",
            float percent = 0.55f, bool single = true)
        {
            return new ObjectiveSnapshot
            {
                Id = id, Name = name, Percent = percent, SinglePosition = single, Position = new MapPoint(x, z)
            };
        }

        public static WorldSnapshot World(params object[] items)
        {
            var world = new WorldSnapshot();
            world.Bases.AddRange(items.OfType<BaseSnapshot>());
            world.LooseFactories.AddRange(items.OfType<FactorySnapshot>());
            world.Rearm.AddRange(items.OfType<RearmSnapshot>());
            world.Objectives.AddRange(items.OfType<ObjectiveSnapshot>());
            return world;
        }

        public static List<SiteLabel> Build(WorldSnapshot world, bool reveal = false, LabelMode mode = LabelMode.Full)
        {
            return OverlayBuilder.Build(world, new OverlayOptions { RevealAll = reveal, Mode = mode });
        }

        public static string Text(BaseSnapshot b, bool reveal = false, LabelMode mode = LabelMode.Full)
        {
            return Build(World(b), reveal, mode).Single().Text;
        }
    }
}
