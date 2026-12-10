using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace ZkData
{
    public class VpnMatch
    {
        /// <summary>"company" or "host"</summary>
        public string RuleType { get; set; }
        /// <summary>The blocked company or host entry that matched.</summary>
        public string Rule { get; set; }
        /// <summary>The whois key, or "reverse dns".</summary>
        public string Field { get; set; }
        /// <summary>The whois value or host name that contains the rule.</summary>
        public string Value { get; set; }

        public override string ToString() => $"blocked {RuleType} '{Rule}' found in {Field}: {Value}";
    }

    public class VpnCheckResult
    {
        public string Ip { get; set; }
        public string RawWhois { get; set; }
        public List<WhoisObject> WhoisObjects { get; set; } = new List<WhoisObject>();
        public string ReverseDns { get; set; }
        public List<VpnMatch> Matches { get; set; } = new List<VpnMatch>();
        /// <summary>Set when the whois query failed. The reverse DNS check still runs.</summary>
        public string Error { get; set; }
        public bool IsBlocked => Matches.Any();
    }

    /// <summary>
    /// Checks an IP against the Blocked VPNs lists (BlockedCompanies and BlockedHosts).
    /// The lobby server login check and the admin whois page both use this class, so they always give the same answer.
    /// </summary>
    public static class VpnChecker
    {
        /// <summary>A blocked company matches if one of these values contains it (case is ignored).</summary>
        public static readonly string[] CompanyFields = { "netname", "org-name", "descr", "role", "remarks" };

        /// <summary>A blocked company matches if one of these values is equal to it (case is ignored). Used for AS numbers, for example AS9009.</summary>
        public static readonly string[] CompanyExactFields = { "origin" };

        /// <summary>A blocked host matches if one of these values, or the reverse DNS name, contains it (case is ignored).</summary>
        public static readonly string[] HostFields = { "abuse-mailbox", "notify" };

        public static VpnCheckResult Check(string ip, ZkDataContext db)
        {
            var companies = db.BlockedCompanies.Select(x => x.CompanyName).ToList();
            var hosts = db.BlockedHosts.Select(x => x.HostName).ToList();
            return Check(ip, companies, hosts);
        }

        public static VpnCheckResult Check(string ip, IEnumerable<string> blockedCompanies, IEnumerable<string> blockedHosts)
        {
            if (!IPAddress.TryParse(ip, out var parsed)) throw new ArgumentException($"Not a valid IP address: {ip}");
            ip = parsed.ToString();

            var result = new VpnCheckResult { Ip = ip };
            try
            {
                result.RawWhois = Whois.QueryRawByIp(ip, true);
                result.WhoisObjects = Whois.Parse(result.RawWhois);
                result.Error = Whois.GetError(result.RawWhois);
                if (result.Error == null && string.IsNullOrWhiteSpace(result.RawWhois)) result.Error = "empty whois answer";
            }
            catch (Exception ex)
            {
                result.Error = ex.GetBaseException().Message;
            }

            try
            {
                result.ReverseDns = Dns.GetHostEntry(ip)?.HostName;
            }
            catch (SocketException) { }

            result.Matches = FindMatches(result.WhoisObjects, result.ReverseDns, blockedCompanies, blockedHosts);
            return result;
        }

        /// <summary>
        /// Objects and remark lines that RIPE adds to every answer. They are the same for every IP, so they are never checked.
        /// Without this, a short entry such as "ripe" or "data" would block every user.
        /// </summary>
        public static bool IsBoilerplateObject(WhoisObject obj) => obj.Values("nic-hdl").Any(x => x.Equals("DUMY-RIPE", StringComparison.OrdinalIgnoreCase));

        public static bool IsBoilerplateRemark(string value) => value.StartsWith("*");

        /// <summary>
        /// Returns the values of one key from all objects, without the RIPE placeholder objects and banner remarks.
        /// </summary>
        public static IEnumerable<string> CheckedValues(IEnumerable<WhoisObject> objects, string key)
        {
            foreach (var obj in objects.Where(x => !IsBoilerplateObject(x)))
            foreach (var value in obj.Values(key))
            {
                if (string.IsNullOrWhiteSpace(value)) continue;
                if (key.Equals("remarks", StringComparison.OrdinalIgnoreCase) && IsBoilerplateRemark(value)) continue;
                yield return value;
            }
        }

        public static List<VpnMatch> FindMatches(IEnumerable<WhoisObject> whoisObjects, string reverseDns, IEnumerable<string> blockedCompanies, IEnumerable<string> blockedHosts)
        {
            var objects = (whoisObjects ?? Enumerable.Empty<WhoisObject>()).ToList();
            var companies = (blockedCompanies ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            var hosts = (blockedHosts ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            var matches = new List<VpnMatch>();

            foreach (var field in CompanyFields)
            foreach (var value in CheckedValues(objects, field))
            foreach (var company in companies)
                if (value.IndexOf(company, StringComparison.OrdinalIgnoreCase) >= 0)
                    matches.Add(new VpnMatch { RuleType = "company", Rule = company, Field = field, Value = value });

            foreach (var field in CompanyExactFields)
            foreach (var value in CheckedValues(objects, field))
            foreach (var company in companies)
                if (value.Trim().Equals(company.Trim(), StringComparison.OrdinalIgnoreCase))
                    matches.Add(new VpnMatch { RuleType = "company", Rule = company, Field = field, Value = value });

            foreach (var field in HostFields)
            foreach (var value in CheckedValues(objects, field))
            foreach (var host in hosts)
                if (value.IndexOf(host, StringComparison.OrdinalIgnoreCase) >= 0)
                    matches.Add(new VpnMatch { RuleType = "host", Rule = host, Field = field, Value = value });

            if (!string.IsNullOrEmpty(reverseDns))
                foreach (var host in hosts)
                    if (reverseDns.IndexOf(host, StringComparison.OrdinalIgnoreCase) >= 0)
                        matches.Add(new VpnMatch { RuleType = "host", Rule = host, Field = "reverse dns", Value = reverseDns });

            return matches;
        }
    }
}
