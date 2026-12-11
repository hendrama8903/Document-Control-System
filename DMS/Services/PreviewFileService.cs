using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using DMS.Common.Models;

namespace DMS.Services
{
    /// <summary>
    /// The PDF files under /Upload/ATTACHMENT/DOCUMENT_TEMP that the preview and print of a document
    /// are served from (concurrency fix, 2026-11-21).
    ///
    /// Before, every view rewrote ONE shared TEMP_&lt;name&gt;_wm.pdf (print: _print_wm.pdf, _x&lt;n&gt;.pdf,
    /// and for a PDF source TEMP_&lt;name&gt;.pdf itself) with the stamps of that viewer and handed its
    /// URL to the browser. Two people opening the same document at the same time overwrote each
    /// other's file, so one could get the other's stamp (MASTER / CONTROLLED / UNCONTROLLED /
    /// OBSOLETE) or a half-written file, and the overwrite failed with "being used by another
    /// process" while a browser was still reading it. Two first viewers of a new revision also both
    /// generated the shared approval PDF into the same file.
    ///
    /// Now there are two kinds of file:
    ///  - the shared cache TEMP_&lt;name&gt;.pdf (approval fields and signatures, no stamps): built once,
    ///    under a lock per file, into a temporary file that is then renamed into place, so a reader
    ///    never sees it half written. Deleting it (approval, new file, profile change) takes the same
    ///    lock. Browsers are never pointed at it.
    ///  - a work file per request, TEMP_&lt;name&gt;_view_&lt;guid&gt;.pdf / _print_&lt;guid&gt;.pdf: a copy of the
    ///    cache stamped for that viewer, which is what the browser loads. Nobody else writes it.
    ///    <see cref="CleanupWorkFiles"/> (Hangfire, hourly) removes the old ones.
    /// The locks are per process; the application runs as a single instance.
    /// </summary>
    public static class PreviewFileService
    {
        public const string TempFolder = "/Upload/ATTACHMENT/DOCUMENT_TEMP/";

        /// <summary>Work files older than this are removed by <see cref="CleanupWorkFiles"/>.</summary>
        public static readonly TimeSpan WorkFileLifetime = TimeSpan.FromHours(2);

        static readonly ConcurrentDictionary<string, object> Locks = new(StringComparer.OrdinalIgnoreCase);

        // TEMP_<name>_view_<guid>.pdf / TEMP_<name>_print_<guid>.pdf, the stamped copies of before
        // this fix (_wm, _print_wm, _x<n>; no longer written) and builds left by a crash (.building.pdf)
        static readonly Regex DisposableFile = new(
            @"^TEMP_.+?((_view|_print)_[0-9a-f]{32}|_print_wm(_x\d+)?|_wm|_x\d+|\.[0-9a-f]{32}\.building)\.pdf$",
            RegexOptions.IgnoreCase);

        static object LockFor(string fullPath) => Locks.GetOrAdd(Path.GetFullPath(fullPath), _ => new object());

        static string Full(string relative) => UploadPath.Root + relative;

        /// <summary>
        /// The shared cache at <paramref name="cacheFullPath"/>, built by <paramref name="build"/>
        /// (which writes the PDF to the path it is given) when it does not exist yet. Concurrent
        /// callers for the same file wait for the one that builds it instead of building it too.
        /// </summary>
        public static DBResult EnsureCache(string cacheFullPath, Func<string, DBResult> build)
        {
            if (File.Exists(cacheFullPath)) return new DBResult(true, "OK");

            lock (LockFor(cacheFullPath))
            {
                return File.Exists(cacheFullPath) ? new DBResult(true, "OK") : BuildHoldingLock(cacheFullPath, build);
            }
        }

        // the caller holds the lock of cacheFullPath
        static DBResult BuildHoldingLock(string cacheFullPath, Func<string, DBResult> build)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFullPath));
            string building = Path.Combine(Path.GetDirectoryName(cacheFullPath),
                Path.GetFileNameWithoutExtension(cacheFullPath) + "." + Guid.NewGuid().ToString("N") + ".building.pdf");
            try
            {
                DBResult built = build(building);
                if (!built.status) return built;
                if (!File.Exists(building)) return new DBResult(false, "The PDF could not be made.");
                File.Move(building, cacheFullPath);
                return built;
            }
            finally
            {
                TryDelete(building);
            }
        }

        /// <summary>Removes the shared cache so the next view builds it again (waits for a build in progress).</summary>
        public static void DeleteCache(string cacheFullPath)
        {
            lock (LockFor(cacheFullPath))
            {
                // a reader copying it (milliseconds) keeps it open; try again briefly before giving up
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (File.Exists(cacheFullPath)) File.Delete(cacheFullPath);
                        return;
                    }
                    catch (IOException) when (attempt < 10)
                    {
                        Thread.Sleep(100);
                    }
                }
            }
        }

        /// <summary>
        /// A new work file for one request, relative path, e.g.
        /// /Upload/ATTACHMENT/DOCUMENT_TEMP/TEMP_&lt;name&gt;_view_&lt;guid&gt;.pdf. <paramref name="baseName"/> is the
        /// document's file name without extension: the /Upload access check finds the document by it.
        /// </summary>
        public static string NewWorkFile(string baseName, string kind)
        {
            Directory.CreateDirectory(Full(TempFolder));
            return TempFolder + "TEMP_" + baseName + "_" + kind + "_" + Guid.NewGuid().ToString("N") + ".pdf";
        }

        /// <summary>
        /// Copies <paramref name="sourceFullPath"/> to a new work file (relative path in
        /// <paramref name="workRelative"/>). With <paramref name="buildIfMissing"/> the source is a shared
        /// cache, built first when missing. Build check and copy happen under ONE hold of the source's
        /// lock: a cache deleted in between (an approval landing while people view the document) would
        /// otherwise fail the copy with "file not found".
        /// </summary>
        public static DBResult CopyToWorkFile(string sourceFullPath, string baseName, string kind,
            Func<string, DBResult> buildIfMissing, out string workRelative)
        {
            workRelative = null;
            string relative = NewWorkFile(baseName, kind);
            lock (LockFor(sourceFullPath))
            {
                if (!File.Exists(sourceFullPath))
                {
                    if (buildIfMissing == null) return new DBResult(false, "File Not Found");
                    DBResult built = BuildHoldingLock(sourceFullPath, buildIfMissing);
                    if (!built.status) return built;
                }
                File.Copy(sourceFullPath, Full(relative));
            }
            workRelative = relative;
            return new DBResult(true, "OK");
        }

        /// <summary>
        /// Removes work files older than <paramref name="maxAge"/> (default <see cref="WorkFileLifetime"/>),
        /// the shared stamped copies written before this fix, and builds a crash left behind. Hangfire, hourly.
        /// </summary>
        public static int CleanupWorkFiles(TimeSpan? maxAge = null)
        {
            string folder = Full(TempFolder);
            if (!Directory.Exists(folder)) return 0;

            DateTime cutoff = DateTime.UtcNow - (maxAge ?? WorkFileLifetime);
            int removed = 0;
            foreach (string file in Directory.EnumerateFiles(folder, "TEMP_*.pdf"))
            {
                if (!DisposableFile.IsMatch(Path.GetFileName(file))) continue;
                if (File.GetLastWriteTimeUtc(file) > cutoff) continue;
                if (TryDelete(file)) removed++;
            }
            return removed;
        }

        /// <summary>Removes every shared cache (profile change: names and signatures in all of them), not the work files in use.</summary>
        public static void DeleteAllCaches()
        {
            string folder = Full(TempFolder);
            if (!Directory.Exists(folder)) return;

            foreach (string file in Directory.GetFiles(folder, "TEMP_*"))
            {
                if (DisposableFile.IsMatch(Path.GetFileName(file))) continue;
                try { DeleteCache(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        public static bool TryDelete(string fullPath)
        {
            try
            {
                if (fullPath != null && File.Exists(fullPath)) File.Delete(fullPath);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>Hangfire entry point for <see cref="PreviewFileService.CleanupWorkFiles"/>.</summary>
    public class PreviewFileCleanupJob
    {
        public int Run() => PreviewFileService.CleanupWorkFiles();
    }
}
