using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;

namespace ZkData
{
    /// <summary>
    /// One RPSL object from a whois answer (inetnum, route, person, role, ...).
    /// A key can appear many times, so the fields are kept as an ordered list.
    /// </summary>
    public class WhoisObject
    {
        public List<KeyValuePair<string, string>> Fields { get; } = new List<KeyValuePair<string, string>>();

        /// <summary>The first key of an RPSL object is its type, for example "inetnum" or "route".</summary>
        public string ObjectType => Fields.Count > 0 ? Fields[0].Key : null;

        public IEnumerable<string> Values(string key) => Fields.Where(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)).Select(x => x.Value);
    }

    public static class Whois
    {
        const string whoisServer = "whois.ripe.net";
        const string sourcesGRS = "ripe-grs,radb-grs,lacnic-grs,jpirr-grs,arin-grs,apnic-grs,afrinic-grs";
        const string sourcesNoGRS = "ripe";

        public const int TimeoutMs = 5000;

        /// <summary>
        /// Returns the raw whois answer for an IP. The caller must pass a valid IP address,
        /// because the value is written into the query line.
        /// </summary>
        public static string QueryRawByIp(string ip, bool useGRS = false)
        {
            var sources = "-s " + (useGRS ? sourcesGRS : sourcesNoGRS);
            return QueryWhois(sources + " -l " + ip);
        }

        public static List<WhoisObject> QueryByIp(string ip, bool useGRS = false) => Parse(QueryRawByIp(ip, useGRS));

        public static string QueryWhois(string command)
        {
            using (var tcp = new TcpClient())
            {
                if (!tcp.ConnectAsync(whoisServer, 43).Wait(TimeoutMs)) throw new TimeoutException($"Connecting to {whoisServer} took more than {TimeoutMs} ms");
                tcp.SendTimeout = TimeoutMs;
                tcp.ReceiveTimeout = TimeoutMs;
                using (var stream = tcp.GetStream())
                {
                    var streamWriter = new StreamWriter(stream);
                    streamWriter.WriteLine(command);
                    streamWriter.Flush();
                    return new StreamReader(stream).ReadToEnd();
                }
            }
        }

        /// <summary>
        /// Returns the first "%ERROR:" line of a whois answer, for example "%ERROR:201: access denied" when RIPE limits the queries.
        /// Returns null if there is no error. "%ERROR:101: no entries found" is not an error: it is the normal answer for local and private IPs.
        /// </summary>
        public static string GetError(string data)
        {
            foreach (var rawLine in (data ?? "").Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("%ERROR:", StringComparison.OrdinalIgnoreCase) && !line.StartsWith("%ERROR:101:", StringComparison.OrdinalIgnoreCase)) return line;
            }
            return null;
        }

        /// <summary>
        /// Parses an RPSL whois answer. Objects are separated by empty lines. Lines that start with '%' are comments.
        /// A line that starts with a space, a tab or '+' continues the value of the previous key; it is stored as one more value of that key.
        /// </summary>
        public static List<WhoisObject> Parse(string data)
        {
            var result = new List<WhoisObject>();
            WhoisObject current = null;
            string lastKey = null;
            foreach (var rawLine in (data ?? "").Split('\n'))
            {
                var line = rawLine.TrimEnd('\r');
                if (line.StartsWith("%")) continue;
                if (string.IsNullOrWhiteSpace(line))
                {
                    current = null;
                    lastKey = null;
                    continue;
                }

                if ((line[0] == ' ' || line[0] == '\t' || line[0] == '+') && current != null && lastKey != null)
                {
                    current.Fields.Add(new KeyValuePair<string, string>(lastKey, line.Substring(1).Trim()));
                    continue;
                }

                var pieces = line.Split(new[] { ':' }, 2);
                if (pieces.Length < 2) continue;
                if (current == null)
                {
                    current = new WhoisObject();
                    result.Add(current);
                }
                lastKey = pieces[0].Trim();
                current.Fields.Add(new KeyValuePair<string, string>(lastKey, pieces[1].Trim()));
            }
            return result;
        }
    }
}
