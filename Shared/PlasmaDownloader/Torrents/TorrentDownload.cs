#region using



#endregion

namespace PlasmaDownloader.Torrents
{
    public class TorrentDownload: Download
    {
        readonly object abortLock = new object();
        bool isAborting;
        bool prepared;
        internal string FileName;

        internal TorrentDownload(string name)
        {
            Name = name;
        }

        public override void Abort()
        {
            lock (abortLock)
            {
                IsAborted = true;
                foreach (var list in neededDownloads) list.Abort();
                // Still asking the server or checking the local file: no transfer will report the end.
                if (!prepared) Finish(false);
            }
        }

        /// <summary>
        /// Ends the preparation and starts the file transfer, if one is needed.
        /// Does neither and returns false if the download was aborted meanwhile.
        /// </summary>
        internal bool FinishPreparation(WebFileDownload transfer)
        {
            lock (abortLock)
            {
                if (IsAborted)
                {
                    Finish(false); // Abort has normally done this; repeating it covers an Abort that threw
                    return false;
                }
                prepared = true;
                if (transfer != null) AddNeededDownload(transfer);
                Finish(true); // with a transfer the download completes when the transfer does
                transfer?.Start();
                return true;
            }
        }

        protected internal override void Finish(bool isComplete)
        {
            if (isAborting) IsAborted = true;
            base.Finish(isComplete);
        }
    }
}