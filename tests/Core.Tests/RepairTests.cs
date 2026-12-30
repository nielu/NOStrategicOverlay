using System.Linq;
using Xunit;
using static NOStrategicOverlay.Core.Tests.TestData;

namespace NOStrategicOverlay.Core.Tests
{
    public class RepairTests
    {
        [Fact]
        public void Buildings_nobody_can_repair_count_in_the_percentage_but_raise_no_request()
        {
            var b = Base();
            b.BuildingsTotal = 4;
            b.BuildingsDestroyed = 2;
            b.BuildingsRepairable = 0;
            Assert.Equal("Base b1\nBuildings 50%", Text(b));
        }

        [Fact]
        public void One_repairable_building_raises_repair()
        {
            var b = Base();
            b.BuildingsTotal = 4;
            b.BuildingsDestroyed = 2;
            b.BuildingsRepairable = 1;
            Assert.Equal("Base b1\nBuildings 50%\nNEEDS: REPAIR", Text(b));
        }

        [Fact]
        public void An_unrepairable_destroyed_factory_raises_no_repair_at_a_base()
        {
            var b = Base();
            b.Factories.Add(Factory(destroyed: true, repairable: false));
            Assert.Equal("Base b1\nIFV factory destroyed", Text(b));
        }

        [Fact]
        public void An_unrepairable_destroyed_factory_raises_no_repair_at_a_site()
        {
            var label = Build(World(Loose("a", info: Factory(destroyed: true, repairable: false)))).Single();
            Assert.Equal("Factory site\nIFV factory destroyed", label.Text);
        }
    }
}
