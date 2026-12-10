using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZkData;

namespace Tests
{
    [TestClass]
    public class WhoisTests
    {
        /// <summary>
        /// Queries RIPE for a known M247 VPN exit. Fails if RIPE changes its answer so that the VPN check no longer works.
        /// </summary>
        [TestMethod]
        [TestCategory("Network")]
        public void LiveRipeQuery()
        {
            var result = VpnChecker.Check("195.242.214.20", new[] { "M247 Europe SRL", "AS9009", "ripe", "personal data" }, new string[0]);
            Assert.IsNull(result.Error, result.Error);
            Assert.IsTrue(VpnChecker.CheckedValues(result.WhoisObjects, "netname").Any(x => x.StartsWith("M247")));
            // only the AS number matches; RIPE boilerplate text does not
            Assert.IsTrue(result.IsBlocked);
            Assert.IsTrue(result.Matches.All(x => x.Field == "origin" && x.Rule == "AS9009"), string.Join("; ", result.Matches));

            var local = VpnChecker.Check("127.0.0.1", new[] { "M247" }, new string[0]);
            Assert.IsNull(local.Error, local.Error);
            Assert.IsFalse(local.IsBlocked);
        }
    }
}
