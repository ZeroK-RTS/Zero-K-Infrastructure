using System.Collections.Concurrent;
using System.Data.Entity;
using System.Data.Entity.Infrastructure;
using System.Runtime.Remoting.Messaging;
using System.Web.Mvc;
using ZeroKWeb.ForumParser;
using ZkData;

namespace ZeroKWeb
{
    /// <summary>
    /// Caches html of forum posts for greater performance
    /// </summary>
    public class ForumPostCache
    {
        public ForumPostCache() {
            ZkDataContext.AfterEntityChange += ZkDataContextOnAfterEntityChange;
        }

        private sealed class CacheEntry
        {
            public string Text;
            public MvcHtmlString Html;
        }

        readonly ConcurrentDictionary<string, CacheEntry> cache = new ConcurrentDictionary<string, CacheEntry>();

        void ZkDataContextOnAfterEntityChange(object sender, ZkDataContext.EntityEntry dbEntityEntry) {
            // Invalidates cache on entity changes
            var post = dbEntityEntry.Entity as ForumPost;
            if (dbEntityEntry.State != EntityState.Added && dbEntityEntry.State != EntityState.Modified) return;
            if (post != null)
            {
                CacheEntry dummy;
                cache.TryRemove(GetKey(post, true), out dummy);
                cache.TryRemove(GetKey(post, false), out dummy);
            } else
            {
                var news = dbEntityEntry.Entity as News;
                if (news != null)
                {
                    CacheEntry dummy;
                    cache.TryRemove(GetKey(news, true), out dummy);
                    cache.TryRemove(GetKey(news, false), out dummy);
                }
            }
        }

        private static string GetKey(ForumPost p, bool? overrideModerator = null) {
            return "p" + p.ForumPostID + "#" + (overrideModerator ?? Global.IsModerator);
        }

        private static string GetKey(News n, bool? overrideModerator = null) {
            return "n" + n.NewsID + "#" + (overrideModerator ?? Global.IsModerator);
        }

        public MvcHtmlString GetCachedHtml(ForumPost post, HtmlHelper html) {
            return GetCachedHtml(GetKey(post), post.Text, html);
        }

        public MvcHtmlString GetCachedHtml(News post, HtmlHelper html)
        {
            return GetCachedHtml(GetKey(post), post.Text, html);
        }

        private MvcHtmlString GetCachedHtml(string key, string text, HtmlHelper html)
        {
            // A request with an older snapshot can refill the cache after edit invalidation.
            CacheEntry entry;
            if (cache.TryGetValue(key, out entry) && entry.Text == text) return entry.Html;

            var parsed = new MvcHtmlString(new ForumWikiParser().TranslateToHtml(text, html));
            // Polls include live totals and controls for the current reader.
            if (text == null || text.IndexOf("[poll]", System.StringComparison.OrdinalIgnoreCase) < 0)
                cache[key] = new CacheEntry { Text = text, Html = parsed };
            return parsed;
        }
    }
}