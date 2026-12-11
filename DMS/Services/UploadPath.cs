namespace DMS.Services
{
    /// <summary>
    /// Where uploaded files live, and the guard on paths sent by the browser.
    ///
    /// Storage (2026-11-10): user files (documents, external documents, user photos and
    /// signatures, the PDF cache) live under &lt;Root&gt;/Upload/ATTACHMENT/. Root is
    /// appsettings "Storage:RootPath" - a folder outside the application, so publishing a new
    /// version never touches the documents - or wwwroot when it is not set (development). Paths
    /// stored in the database stay "/Upload/ATTACHMENT/...", so moving the storage needs no data
    /// change: Startup serves /Upload from Root, and code builds physical paths as
    /// Root + "/Upload/...".
    ///
    /// Path guard (security fix 2026-11-06): many endpoints take a file path from the browser and
    /// read or delete it. "/../appsettings.json" or "/Upload/../../x" could escape the upload
    /// folder, so <see cref="Resolve"/> only returns paths inside &lt;Root&gt;/Upload/ATTACHMENT/.
    /// </summary>
    public static class UploadPath
    {
        /// <summary>Folder that holds Upload/ATTACHMENT. Set once in Startup.Configure.</summary>
        public static string Root { get; private set; }

        /// <summary>Use the configured storage folder, or wwwroot when none is configured.</summary>
        public static void Configure(string configuredRoot, string webRootPath)
        {
            Root = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredRoot) ? webRootPath : configuredRoot.Trim())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(Path.Combine(Root, "Upload", "ATTACHMENT"));
        }

        /// <summary>
        /// Full path of a relative path such as "/Upload/ATTACHMENT/DOCUMENT_TRANSACTION/x.xlsx", when
        /// it really is inside &lt;Root&gt;/Upload/ATTACHMENT/; otherwise null. The first parameter is
        /// kept for the existing callers and only used before Root is configured.
        /// </summary>
        public static string Resolve(string webRootPath, string relativePath)
        {
            string baseFolder = Root ?? webRootPath;
            if (string.IsNullOrWhiteSpace(baseFolder) || string.IsNullOrWhiteSpace(relativePath)) return null;

            string root = Path.GetFullPath(Path.Combine(baseFolder, "Upload", "ATTACHMENT"))
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            string relative = relativePath.Trim().Replace('\\', '/').TrimStart('/');
            if (relative.Length == 0 || relative.Contains('\0') || relative.Contains(':')) return null;

            string full;
            try
            {
                full = Path.GetFullPath(Path.Combine(baseFolder, relative));
            }
            catch (Exception)
            {
                return null;
            }

            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
        }

        /// <summary>
        /// Creates a new, empty file &lt;folder&gt;&lt;prefix&gt;-&lt;time&gt;&lt;extension&gt; for an upload and returns it
        /// open for writing; its name goes to <paramref name="fileName"/>. Same name pattern as before,
        /// but never someone else's file (concurrency, 2026-11-21): the time is DateTime.Now.ToFileTime(),
        /// and the Windows clock moves only every ~1-15 ms, so two uploads with the same prefix in the
        /// same tick ("User", "Signature", or two documents with the same title) got the same name and
        /// FileMode.Create overwrote the first file - one user's signature could become another's.
        /// CreateNew fails on an existing name, and the next number is tried.
        /// </summary>
        public static FileStream CreateUniqueFile(string folderFullPath, string prefix, string extension, out string fileName)
        {
            Directory.CreateDirectory(folderFullPath);
            long stamp = DateTime.Now.ToFileTime();
            for (int attempt = 0; ; attempt++)
            {
                fileName = prefix + "-" + (stamp + attempt) + extension;
                string fullPath = Path.Combine(folderFullPath, fileName);
                try
                {
                    return new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write);
                }
                catch (IOException) when (attempt < 1000 && File.Exists(fullPath))
                {
                    // taken by a concurrent upload: next number
                }
            }
        }
    }
}
