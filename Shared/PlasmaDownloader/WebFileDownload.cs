using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using PlasmaShared;
using ZkData;

namespace PlasmaDownloader
{
  public class WebFileDownload: Download
  {
    readonly string targetFilePath;
    readonly string tempFilePath;
    readonly string url;
    WebClient wc;
    internal long? RegisteredLength { get; set; }

    public WebFileDownload(string url, string targetFilePath, string tempFolder, string name = null)
    {
      Name = name ?? url;
      this.url = url;
      this.targetFilePath = targetFilePath;
      if (tempFolder != null) tempFilePath = Utils.MakePath(tempFolder, Path.GetFileName(targetFilePath));
      else tempFilePath = Path.GetTempFileName();
    }

    public void Start()
    {
      var newWebClient = new WebClient { Proxy = null };
      wc = newWebClient;
      newWebClient.DownloadProgressChanged += wc_ProgressChanged;
      newWebClient.DownloadFileCompleted += wc_DownloadFileCompleted;
      newWebClient.DownloadFileAsync(new Uri(url), tempFilePath, this);
    }

    public override void Abort()
    {
        IsAborted = true;
        wc.CancelAsync();
    }

    void wc_DownloadFileCompleted(object sender, AsyncCompletedEventArgs e)
    {
      if (e.Error != null || e.Cancelled)
      {
        Trace.TraceError("{0} failed {1}", Name, e.Error);
        Finish(false);
      }
      else
      {
        try
        {
          // A mirror can serve a newer archive than the registered torrent.
          var expected = long.TryParse(wc.ResponseHeaders?["Content-Length"], out var length)
            ? length : RegisteredLength;

          var received = new FileInfo(tempFilePath).Length;
          if (expected.HasValue && received != expected.Value)
          {
            Trace.TraceError("{0} failed: expected {1} bytes, received {2}", Name, expected, received);
            Utils.SafeDelete(tempFilePath);
            Finish(false);
            return;
          }

          if (RegisteredLength.HasValue && received != RegisteredLength.Value)
            Trace.TraceWarning("{0} matched HTTP Content-Length ({1} bytes) but the registered size is {2} bytes", Name, received, RegisteredLength);

          tempFilePath.RenameWithOverwrite(targetFilePath);
          Trace.TraceInformation("{0} Completed - {1}", Name, Utils.PrintByteLength(received));
        }
        catch (Exception ex)
        {
          Trace.TraceError("Error moving file from {0} to {1}: {2}", tempFilePath, targetFilePath, ex);
          Finish(false);
          return;
        }
        Finish(true);
      }
    }


    void wc_ProgressChanged(object sender, DownloadProgressChangedEventArgs e)
    {
      Length = (int)e.TotalBytesToReceive;
      IndividualProgress = e.ProgressPercentage;
    }
  }
}