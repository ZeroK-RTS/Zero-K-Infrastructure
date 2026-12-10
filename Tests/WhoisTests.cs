using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZkData;

namespace Tests
{
    [TestClass]
    public class WhoisTests
    {
        // Answer of whois.ripe.net to "-s ripe-grs,radb-grs,... -l 195.242.214.20" (M247 VPN exit, December 2026).
        // A continuation line was added to the inetnum descr to cover RPSL continuation parsing.
        const string M247Answer = @"% This is the RIPE Database query service.
% The objects are in RPSL format.
%
% The RIPE Database is subject to Terms and Conditions.
% See https://docs.db.ripe.net/terms-conditions.html

% Information related to '195.242.214.0 - 195.242.214.255'

inetnum:        195.242.214.0 - 195.242.214.255
netname:        M247-LTD-Quebec
descr:          M247 LTD Quebec Infrastructure
                Hosting and VPN services
country:        CA
geoloc:         45.4977 -73.5709
admin-c:        DUMY-RIPE
tech-c:         DUMY-RIPE
status:         ASSIGNED PA
mnt-by:         GLOBALAXS-MNT
mnt-routes:     GLOBALAXS-MNT
mnt-domains:    GLOBALAXS-MNT
remarks:        --------------LEGAL CONCERNS-----------------------------
remarks:        For any legal requests, please send an email
remarks:        to ro-legal@m247.com for a maximum 48hours response.
remarks:        ---------------------------------------------------------
created:        2015-04-03T15:34:22Z
last-modified:  2026-03-09T15:09:59Z
source:         RIPE-GRS
remarks:        ****************************
remarks:        * THIS OBJECT IS MODIFIED
remarks:        * Please note that all data that is generally regarded as personal
remarks:        * data has been removed from this object.
remarks:        * To view the original object, please query the RIPE Database at:
remarks:        * http://www.ripe.net/whois
remarks:        ****************************

person:         Placeholder Person Object
address:        RIPE Network Coordination Centre
address:        P.O. Box 10096
address:        1001 EB Amsterdam
address:        The Netherlands
phone:          +31 20 535 4444
nic-hdl:        DUMY-RIPE
mnt-by:         RIPE-DBM-MNT
remarks:        **********************************************************
remarks:        * This is a placeholder object to protect personal data.
remarks:        * To view the original object, please query the RIPE
remarks:        * Database at:
remarks:        * http://www.ripe.net/whois
remarks:        **********************************************************
created:        2009-11-11T16:36:07Z
last-modified:  2026-03-20T13:26:57Z
source:         RIPE

% Information related to '195.242.214.0/24AS9009'

route:          195.242.214.0/24
origin:         AS9009
mnt-by:         GLOBALAXS-MNT
created:        2025-08-20T15:17:24Z
last-modified:  2026-03-09T15:10:07Z
source:         RIPE-GRS

% Information related to '195.242.212.0/22AS9009'

route:          195.242.212.0/22
descr:          M247 Ltd
origin:         AS9009
mnt-by:         MAINT-AS9009
last-modified:  2023-11-13T15:54:44Z
source:         RADB-GRS

% This query was served by the RIPE Database Query Service version 1.125 (ABERDEEN)
";

        static string[] Match(string company = null, string host = null, string reverseDns = null)
        {
            var objects = Whois.Parse(M247Answer.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            return VpnChecker.FindMatches(objects,
                    reverseDns,
                    company == null ? new string[0] : new[] { company },
                    host == null ? new string[0] : new[] { host })
                .Select(x => $"{x.Field}={x.Value}")
                .ToArray();
        }

        [TestMethod]
        public void ParsesObjectsAndAllValues()
        {
            var objects = Whois.Parse(M247Answer);
            CollectionAssert.AreEqual(new[] { "inetnum", "person", "route", "route" }, objects.Select(x => x.ObjectType).ToArray());
            CollectionAssert.AreEqual(new[] { "M247 LTD Quebec Infrastructure", "Hosting and VPN services" }, objects[0].Values("descr").ToArray());

            // values from all objects; placeholder person object and "*" banner remarks are left out
            CollectionAssert.AreEqual(new[] { "M247 LTD Quebec Infrastructure", "Hosting and VPN services", "M247 Ltd" },
                VpnChecker.CheckedValues(objects, "descr").ToArray());
            Assert.AreEqual(4, VpnChecker.CheckedValues(objects, "remarks").Count());
            CollectionAssert.AreEqual(new[] { "AS9009", "AS9009" }, VpnChecker.CheckedValues(objects, "origin").ToArray());
        }

        [TestMethod]
        public void MatchesBlockedCompanies()
        {
            // ISP name from whatismyipaddress.com is not in the whois answer
            Assert.AreEqual(0, Match("M247 Europe SRL").Length);

            CollectionAssert.AreEqual(new[] { "netname=M247-LTD-Quebec", "descr=M247 LTD Quebec Infrastructure", "descr=M247 Ltd", "remarks=to ro-legal@m247.com for a maximum 48hours response." },
                Match("m247"));

            // route object descr and continuation lines are checked
            CollectionAssert.AreEqual(new[] { "descr=M247 LTD Quebec Infrastructure", "descr=M247 Ltd" }, Match("M247 Ltd"));
            CollectionAssert.AreEqual(new[] { "descr=Hosting and VPN services" }, Match("vpn services"));

            // AS number must be equal, not a part
            CollectionAssert.AreEqual(new[] { "origin=AS9009", "origin=AS9009" }, Match("as9009"));
            Assert.AreEqual(0, Match("AS900").Length);
            Assert.AreEqual(0, Match("9009").Length);
        }

        [TestMethod]
        public void IgnoresRipeBoilerplate()
        {
            // these appear in every GRS answer; matching them would block every user
            foreach (var text in new[] { "ripe", "RIPE Network", "Amsterdam", "personal data", "OBJECT IS MODIFIED", "Placeholder", "DUMY", "   " })
                Assert.AreEqual(0, Match(text).Length, text);
        }

        [TestMethod]
        public void MatchesBlockedHosts()
        {
            Assert.AreEqual(0, Match(host: "m247.com").Length, "no abuse-mailbox or notify in this answer");
            CollectionAssert.AreEqual(new[] { "reverse dns=mail.ohtele.com" }, Match(host: "OHTELE.com", reverseDns: "mail.ohtele.com"));
            Assert.AreEqual(0, Match(host: "ohtele", reverseDns: null).Length);

            var objects = Whois.Parse("inetnum: 1.2.3.0 - 1.2.3.255\nnetname: X\n\nrole: Abuse team\nabuse-mailbox: abuse@SomeVpn.example\nnotify: noc@other.example\n");
            CollectionAssert.AreEqual(new[] { "abuse-mailbox=abuse@SomeVpn.example" },
                VpnChecker.FindMatches(objects, null, new string[0], new[] { "somevpn.example" }).Select(x => $"{x.Field}={x.Value}").ToArray());
        }

        [TestMethod]
        public void DetectsWhoisErrors()
        {
            Assert.IsNull(Whois.GetError(M247Answer));
            // normal answer for local and private IPs
            Assert.IsNull(Whois.GetError("% This is the RIPE Database query service.\r\n\r\n%ERROR:101: no entries found\r\n% No entries found in source RIPE-GRS.\r\n"));
            Assert.AreEqual("%ERROR:201: access denied for 1.2.3.4", Whois.GetError("% This is the RIPE Database query service.\n\n%ERROR:201: access denied for 1.2.3.4\n%\n% Sorry, access from your host has been permanently\n% denied because of a repeated excessive querying.\n"));
        }

        [TestMethod]
        [TestCategory("Network")]
        public void LiveRipeQuery()
        {
            var result = VpnChecker.Check("195.242.214.20", new[] { "M247 Europe SRL", "AS9009" }, new string[0]);
            Assert.IsNull(result.Error, result.Error);
            Assert.IsTrue(result.IsBlocked);
            Assert.IsTrue(result.Matches.All(x => x.Field == "origin" && x.Rule == "AS9009"));
            Assert.IsTrue(VpnChecker.CheckedValues(result.WhoisObjects, "netname").Any(x => x.StartsWith("M247")));

            var local = VpnChecker.Check("127.0.0.1", new[] { "M247" }, new string[0]);
            Assert.IsNull(local.Error, local.Error);
            Assert.IsFalse(local.IsBlocked);
        }
    }
}
