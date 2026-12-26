#region using

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using Newtonsoft.Json;
using PlasmaShared;
using ZkData;
using ZkData.UnitSyncLib;
using Timer = System.Timers.Timer;

#endregion

namespace PlasmaDownloader.Packages
{
    public class RepositoryCache
    {
        public List<PackageDownloader.Repository> Repositories = new List<PackageDownloader.Repository>();
    }

    public class PackageDownloader : IDisposable
    {
        string masterContent;
        const string MasterUrl = "http://repos.springrts.com/";

        readonly PlasmaDownloader plasmaDownloader;
        List<Repository> repositories = new List<Repository>();

        public List<Repository> Repositories { get { return repositories; } }

        public event EventHandler PackagesChanged = delegate { };

        public DateTime MasterLastModified;


        
        public PackageDownloader(PlasmaDownloader plasmaDownloader)
        {
            this.plasmaDownloader = plasmaDownloader;
            LoadRepositories();
        }

        public void Dispose()
        {
        }


        public Version GetByInternalName(string name)
        {
            foreach (var repo in repositories)
            {
                Version version;
                if (!string.IsNullOrEmpty(repo.BaseUrl) && repo.VersionsByInternalName.TryGetValue(name, out version)) return version;
            }
            return null;
        }

        public Version GetByTag(string tag)
        {
            foreach (var repo in repositories)
            {
                Version version;
                if (!string.IsNullOrEmpty(repo.BaseUrl) && repo.VersionsByTag.TryGetValue(tag, out version)) return version;
            }
            return null;
        }

        public string[] GetPackageDependencies(string packageNameTag)
        {
            List<Repository> repositoriesCopy;
            lock (repositories) repositoriesCopy = Repositories.ToList();
            foreach (var repo in repositoriesCopy)
            {
                if (!string.IsNullOrEmpty(repo.BaseUrl))
                {
                    Version versionEntry;
                    if (repo.VersionsByTag.TryGetValue(packageNameTag, out versionEntry)) return versionEntry.Dependencies;

                    if (repo.VersionsByInternalName.TryGetValue(packageNameTag, out versionEntry)) return versionEntry.Dependencies;
                }
            }
            return null;
        }

        internal PackageDownload GetPackageDownload(string name)
        {
            var down = new PackageDownload(name, plasmaDownloader);
            down.Start();
            return down;
        }


        public Tuple<Repository, Version> FindEntry(string name)
        {
            List<Repository> repositoriesCopy;
            lock (repositories) repositoriesCopy = Repositories.ToList();
            foreach (var repo in repositoriesCopy)
            {
                if (!string.IsNullOrEmpty(repo.BaseUrl))
                {
                    Version versionEntry;
                    if (repo.VersionsByTag.TryGetValue(name, out versionEntry))
                    {
                        // find by package name
                        return Tuple.Create(repo, versionEntry);
                    }

                    if (repo.VersionsByInternalName.TryGetValue(name, out versionEntry))
                    {
                        // find by internal name
                        return Tuple.Create(repo, versionEntry);
                    }
                }
            }
            return null;
        }


        object refreshLocker = new object();

        /// <summary>
        /// Refreshes the repository the package belongs to, all repositories if it has none or is not found there
        /// </summary>
        public Task<bool> LoadMasterAndVersions(string packageName)
        {
            return Task.Factory.StartNew(() => { lock (refreshLocker) return RefreshVersions(packageName); });
        }

        public bool DoMasterRefresh()
        {
            lock (refreshLocker) return RefreshVersions(null);
        }

        bool RefreshVersions(string packageName)
        {
            var hasChanged = false;
            try
            {
                try
                {
                    var repoList = Utils.DownloadFile(MasterUrl + "/repos.gz", MasterLastModified);
                    try
                    {
                        if (repoList.WasModified)
                        {
                            if (ParseMaster(new GZipStream(new MemoryStream(repoList.Content), CompressionMode.Decompress))) hasChanged = true;
                            MasterLastModified = repoList.DateModified;
                        }
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceError("Error parsing package master {0}", ex);
                    }

                }
                catch (Exception ex)
                {
                    Trace.TraceWarning("Error loading package master from " + MasterUrl);
                }


                List<Repository> all;
                lock (repositories) all = repositories.ToList();
                var wanted = packageName != null ? all.Where(x => x.MayContain(packageName)).ToList() : all;

                hasChanged = RefreshRepositories(wanted);
                if (packageName != null && (wanted.Count == 0 || FindEntry(packageName) == null))
                {
                    if (RefreshRepositories(all.Except(wanted).ToList())) hasChanged = true;
                }

                if (hasChanged)
                {
                    Trace.TraceInformation("PackageRefresh complete - packages changed");
                    SaveRepositories();
                    Utils.StartAsync(() => PackagesChanged(this, EventArgs.Empty));
                }
            }
            catch (Exception ex)
            {
                Trace.TraceError("General error refreshing packages: {0}", ex);
            }
            return hasChanged;
        }

        bool RefreshRepositories(List<Repository> toRefresh)
        {
            var waiting = new List<Task<Repository.RefreshResponse>>();
            foreach (var entry in toRefresh)
            {
                try
                {
                    var r = entry.Refresh(this.plasmaDownloader.SpringPaths.WritableDirectory);
                    waiting.Add(r);
                }
                catch (Exception ex)
                {
                    Trace.TraceError("Could not refresh repository {0}: {1}", entry.BaseUrl, ex);
                }
            }

            Task.WaitAll(waiting.ToArray()); //wait until all "repositories" element finish downloading.

            return waiting.Any(y => y?.Result.HasChanged == true);
        }



        void LoadRepositories()
        {
            var path = Utils.MakePath(plasmaDownloader.SpringPaths.Cache, "repositories.json");
            try
            {
                if (File.Exists(path))
                {
                    lock (repositories)
                    {
                        repositories = JsonConvert.DeserializeObject<RepositoryCache>(File.ReadAllText(path)).Repositories;
                    }
                }
                else Trace.TraceWarning("PackageDownloader : File don't exist : {0}", path);
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("Could not load repository cache from {0}: {1}", path, ex);
            }
        }


        bool ParseMaster(Stream stream)
        {
            var reader = new StreamReader(stream);
            var newContent = reader.ReadToEnd();

            lock (repositories)
            {
                var toDel = new List<Repository>(repositories);

                foreach (var line in newContent.Split('\n'))
                {
                    var args = line.Split(',');
                    if (args.Length < 2) continue;
                    var baseUrl = args[1];

                    var repo = repositories.SingleOrDefault(x => x.BaseUrl == baseUrl);
                    if (repo != null) toDel.Remove(repo);
                    else
                    {
                        repo = new Repository(baseUrl);
                        repositories.Add(repo);
                    }
                    repo.ShortName = args[0];
                }

                if (toDel.Count > 0) foreach (var del in toDel) repositories.Remove(del);
            }

            if (newContent != masterContent)
            {
                masterContent = newContent;
                return true;
            }
            else return false;
        }

        void SaveRepositories()
        {
            var path = Utils.MakePath(plasmaDownloader.SpringPaths.Cache, "repositories.json");
            lock (repositories)
            {
                File.WriteAllText(path, JsonConvert.SerializeObject(new RepositoryCache() { Repositories = repositories }));
            }
        }



        [Serializable]
        public class Repository
        {
            Dictionary<string, Version> versionsByInternalName = new Dictionary<string, Version>();
            Dictionary<string, Version> versionsByTag = new Dictionary<string, Version>();

            public string BaseUrl { get; set; }
            public string ShortName { get; set; }
            public DateTime LastModified { get; set; }

            public Dictionary<string, Version> VersionsByInternalName { get { return versionsByInternalName; } }

            public Dictionary<string, Version> VersionsByTag { get { return versionsByTag; } }

            public Repository() { }

            public Repository(string baseUrl)
            {
                BaseUrl = baseUrl;
            }

            /// <summary>
            /// A tag such as zk:stable starts with the short name of its repository, other names are looked up in the known versions
            /// </summary>
            public bool MayContain(string packageName)
            {
                var tagEnd = packageName.IndexOf(':');
                if (tagEnd >= 0) return ShortName == packageName.Substring(0, tagEnd);
                return versionsByInternalName.ContainsKey(packageName);
            }

            public Task<RefreshResponse> Refresh(string writableRoot)
            {
                return Task.Factory.StartNew(() =>
                {
                    var res = new RefreshResponse();

                    try
                    {
                        var file = Utils.DownloadFile(BaseUrl + "/versions.gz", LastModified);
                        if (file.WasModified)
                        {
                            List<Version> changes;
                            ParseVersionList(file.Content, out changes);
                            res.ChangedVersions = changes;
                            LastModified = file.DateModified;

                            var uri = new Uri(BaseUrl);
                            var pathString = uri.Host + uri.PathAndQuery + uri.Fragment;
                            
                            var targetFolder = Path.Combine(writableRoot, "rapid", pathString);
                            if (!Directory.Exists(targetFolder)) Directory.CreateDirectory(targetFolder);

                            var targetPath = Path.Combine(targetFolder, "versions.gz");
                            if (!File.Exists(targetPath) || !File.ReadAllBytes(targetPath).SequenceEqual(file.Content))
                            {
                                File.WriteAllBytes(targetPath, file.Content);
                                res.HasChanged = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceError("Error reading version list from {0}: {1}", BaseUrl, ex);
                    }
                    return res;
                });
            }

            void ParseVersionList(byte[] input, out List<Version> changedVersions)
            {
                var newVersionsByTag = new Dictionary<string, Version>();
                var newVersionsByName = new Dictionary<string, Version>();
                changedVersions = new List<Version>();
                var stream = new StreamReader(new GZipStream(new MemoryStream(input), CompressionMode.Decompress));

                while (!stream.EndOfStream)
                {
                    var line = stream.ReadLine();
                    var ar = line.Split(',');
                    var versionName = ar[0];
                    var versionHash = ar[1];
                    var deps = ar[2];
                    var internalName = ar[3];
                    var dependencies = deps != null ? deps.Split('|') : null;
                    if (dependencies != null) dependencies = dependencies.Where(x => !UnitSync.DependencyExceptions.Contains(x) && !string.IsNullOrEmpty(x)).ToArray();
                    var versionEntry = new Version(versionName, new Hash(versionHash), dependencies, internalName);
                    Version oldRev;

                    if (versionsByTag.TryGetValue(versionName, out oldRev)) if (oldRev.Hash != versionEntry.Hash) changedVersions.Add(versionEntry);
                    newVersionsByTag[versionName] = versionEntry;
                    newVersionsByName[internalName] = versionEntry;
                }
                versionsByTag = newVersionsByTag;
                versionsByInternalName = newVersionsByName;
            }

            public class RefreshResponse
            {
                public List<Version> ChangedVersions { get; internal set; }
                public bool HasChanged { get; internal set; }
            }
        }

        [Serializable]
        public class Version
        {
            public string[] Dependencies { get; private set; }
            public Hash Hash { get; private set; }
            public string InternalName { get; private set; }
            public string Name { get; private set; }

            public Version(string name, Hash hash, IEnumerable<string> dependencies, string internalName)
            {
                Hash = hash;
                Name = name;
                Dependencies = dependencies.ToArray();
                InternalName = internalName;
            }


            public MemoryStream ReadFile(SpringPaths paths, string namePath)
            {
                var sdpPath = Path.Combine(paths.WritableDirectory, "packages", $"{Hash}.sdp");
                var sdpZkPath = Path.ChangeExtension(sdpPath, "sdpzk");

                return ReadFileFromSdp(paths, namePath, sdpPath) ?? ReadFileFromSdp(paths, namePath, sdpZkPath);
            }

            private static MemoryStream ReadFileFromSdp(SpringPaths paths, string namePath, string sdpPath)
            {
                if (File.Exists(sdpPath))
                {
                    SdpArchive sdp;
                    using (var fs = new FileStream(sdpPath, FileMode.Open)) sdp = new SdpArchive(new GZipStream(fs, CompressionMode.Decompress));

                    var entry = sdp.Files.FirstOrDefault(x => x.Name.ToLower() == namePath.Replace('\\', '/').ToLower());
                    if (entry != null)
                    {
                        return new Pool(paths).ReadFromStorageDecompressed(entry.Hash);
                    }
                }
                return null;
            }
        }
    }
}