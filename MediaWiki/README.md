# Zero-K wiki (MediaWiki)

Configuration and local code for the wiki at https://zero-k.info/mediawiki/.
MediaWiki itself and the uploaded images are **not** in this repo; this folder holds
only what is ours, so the wiki can be rebuilt on a fresh MediaWiki download.

## Current setup (December 2026)

| Part | Version / location |
|---|---|
| MediaWiki | 1.47.0 LTS (supported until Nov 2029) |
| PHP | 8.5 NTS x64 in `C:\Program Files\PHP\v8.5`, FastCGI under IIS |
| SQL Server driver | Microsoft sqlsrv 5.14 (`php_sqlsrv.dll`, used by the Steam login) |
| Wiki database | MySQL 8.0, database `wikidb229_147` |
| Folder | `C:\Projekty\zero-k.info\www\mediawiki` (IIS application `/mediawiki`, app pool `mediawikipool`) |
| Temp folder | `C:\MediaWikiTemp` (Modify for `IIS AppPool\mediawikipool` only) |
| DB credentials | `C:\projekty\mediawiki_auth.php` (server only, not in the repo) |

## Contents

| Path | What it is |
|---|---|
| `LocalSettings.example.php` | The live `LocalSettings.php` with secrets replaced by placeholders (`$wgSecretKey`, `$wgUpgradeKey`, `$wgSteamAuth_Key`). |
| `web.config` | IIS config for the `/mediawiki` app: PHP 8.5 handler for this app only, short URLs (`/mediawiki/Page` → `index.php?title=Page`), blocks code/installer folders, no script execution under `images/`. |
| `extensions/ZKSteamAuth/` | Our extension: "Sign in with Steam" as a PluggableAuth 7 plugin. Validates the Steam OpenID login, then maps the SteamID to the Zero-K account name with a parameterized query on the Zero-K SQL Server `Accounts` table. Bundles LightOpenID (`includes/openid.php`, MIT). |
| `extensions/Highlightjs_Integration/` | Third-party extension 1.2 (AGPL-3.0), modified to run on MediaWiki 1.43+: manifest v2, removed hook type hints, `MediaWiki\Html\Html`. Contains only the highlight.js files it actually loads. |
| `patches/Scribunto-windows-proc_open.patch` | Required on Windows: Scribunto's extra quoting breaks `proc_open()` with PHP 8, so every Lua template fails. **Re-apply after every Scribunto update.** |
| `php/php.ini-overrides.ini` | Block appended to `php.ini-production`. |
| `site-css/` | Copies of the wiki pages `MediaWiki:Vector.css` (dark theme) and `MediaWiki:Common.css`. The live versions are wiki pages; edit them on the wiki, these copies are for reference only. |

## Rebuilding the wiki

1. Download MediaWiki 1.47 from https://www.mediawiki.org/wiki/Download (verify the GPG signature) and extract it.
2. Get the REL1_47 builds of these extensions from https://www.mediawiki.org/wiki/Special:ExtensionDistributor:
   PluggableAuth, DeleteBatch, YouTube; skins CologneBlue and Modern. Scribunto ships with MediaWiki.
3. Copy `extensions/*` from this folder into the wiki's `extensions/`.
4. Apply the Scribunto patch from the wiki's `extensions/Scribunto` folder:
   `git apply ../../path/to/patches/Scribunto-windows-proc_open.patch` (or `patch -p1`).
5. Copy `web.config`, and `LocalSettings.example.php` as `LocalSettings.php`; fill in the secrets.
6. Copy the `images/` folder from the old wiki.
7. Run `php maintenance/run.php update` against the database.
8. Remove the MediaWiki documentation files from the wiki's top folder (`FAQ`, `README.md`, `INSTALL`, etc.):
   IIS serves the file `FAQ` instead of the wiki page `/mediawiki/FAQ`.

## Notes

- The zero-k.info website reads recent wiki edits from `api.php` (`Zero-K.info/AppCode/MediaWikiRecentChanges.cs`).
- Changes to IIS `applicationHost.config` restart every ASP.NET app on the server, including zero-k.info.
  Put wiki-only settings in the wiki's own `web.config`.
- Upgrade history: 1.34 → 1.35 → 1.43 → 1.47 on 2026-12-10. On 1.35, `maintenance/cleanupUsersWithNoId.php --prefix=imported`
  must run before `update.php`, or imported revisions lose their author.
