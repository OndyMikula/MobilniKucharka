using Android.Net.Sip;
using MobilniKucharka.Services.Backup;
using System.IO.Compression;

namespace MobilniKucharka.Services
{
    // Jedna položka seznamu exportu: soubor v AppData, nebo virtuální preferences_backup.json
    public sealed record ExportItem(string RelativePath, bool IsPreferences, long SizeBytes);

    public static class DataBackupService
    {
        // Interní adresáře .NET/Android tooling (např. fast-deploy override), nikdy ne uživatelská data
        private static readonly string[] ExcludedFolderNames = [".__override__"];
        private static readonly string[] LogFileNames = ["log.txt", "log.prev.txt"];

        private static bool IsExcludedPath(string relativePath)
        {
            var segments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return segments.Any(s =>
                ExcludedFolderNames.Contains(s, StringComparer.OrdinalIgnoreCase) ||
                (s.StartsWith('.') && s.Length > 1));
        }

        private static bool IsLogEntry(string entryPath) =>
            LogFileNames.Contains(entryPath, StringComparer.OrdinalIgnoreCase);

        private static bool TryGetDestinationPath(string targetDirectory, string archivePath, out string destinationPath)
        {
            destinationPath = string.Empty;

            if (Path.IsPathRooted(archivePath)) return false;

            string targetRoot = Path.GetFullPath(targetDirectory);
            string targetRootWithSeparator = targetRoot.EndsWith(Path.DirectorySeparatorChar)
                ? targetRoot
                : targetRoot + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(targetRoot, archivePath));

            if (!candidate.StartsWith(targetRootWithSeparator, StringComparison.OrdinalIgnoreCase)) return false;

            destinationPath = candidate;
            return true;
        }

        private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".heic"];

        // Obrázky jdou v seznamu exportu až za systémové soubory
        public static bool IsImageItem(ExportItem item) =>
            !item.IsPreferences && ImageExtensions.Contains(Path.GetExtension(item.RelativePath), StringComparer.OrdinalIgnoreCase);

        private static int SortPriority(ExportItem item)
        {
            if (string.Equals(item.RelativePath, "kucharka.db3", StringComparison.OrdinalIgnoreCase)) return 0;
            if (item.IsPreferences) return 1;
            if (IsLogEntry(item.RelativePath)) return 2;
            return IsImageItem(item) ? 4 : 3;
        }

        private static long SafeLength(string fullPath)
        {
            try
            {
                return new FileInfo(fullPath).Length;
            }
            catch (Exception ex)
            {
                AppLog.WriteWarn(AppErrorCodes.BackupExport, "Backup", $"size unavailable: {Path.GetFileName(fullPath)} ({ex.GetType().Name})");
                return 0;
            }
        }

        // Všechno, co by skončilo v záložním zipu, plus log soubory (leží v AppData)
        public static Task<List<ExportItem>> GetExportItemsAsync()
        {
            string sourceDir = FileSystem.AppDataDirectory;

            return Task.Run(() =>
            {
                var items = new List<ExportItem>();

                foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(sourceDir, file);
                    if (IsExcludedPath(relative)) continue;

                    items.Add(new ExportItem(relative, false, SafeLength(file)));
                }

                items.Add(new ExportItem(PreferencesBackupService.FileNameInZip, true, 0));

                return items
                    .OrderBy(SortPriority)
                    .ThenBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            });
        }

        // Export všeho (jako dřív)
        public static async Task<string> ExportAsync(IProgress<double>? progress = null)
        {
            var items = await GetExportItemsAsync();
            return await ExportSelectedAsync(items, progress);
        }

        // 1 položka = samostatný soubor, 2 a více = zip
        public static async Task<string> ExportSelectedAsync(IReadOnlyList<ExportItem> selected, IProgress<double>? progress = null)
        {
            if (selected.Count == 0)
                throw new ArgumentException("No items selected.", nameof(selected));

            AppLog.WriteInfo("Backup", $"export of {selected.Count} item(s)");

            // Fronta logu musí být na disku dřív, než se log.txt kopíruje
            await AppLog.FlushAsync();

            string sourceDir = FileSystem.AppDataDirectory;

            return selected.Count == 1
                ? await ExportSingleAsync(selected[0], sourceDir, progress)
                : await ExportZipAsync(selected, sourceDir, progress);
        }

        private static async Task<string> ExportSingleAsync(ExportItem item, string sourceDir, IProgress<double>? progress)
        {
            string exportPath = Path.Combine(FileSystem.CacheDirectory, Path.GetFileName(item.RelativePath));
            if (File.Exists(exportPath)) File.Delete(exportPath);

            if (item.IsPreferences)
            {
                await File.WriteAllTextAsync(exportPath, PreferencesBackupService.CaptureAsJson());
            }
            else
            {
                string sourcePath = Path.Combine(sourceDir, item.RelativePath);

                await Task.Run(() =>
                {
                    using var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var target = File.Create(exportPath);
                    source.CopyTo(target);
                });
            }

            progress?.Report(1.0);
            return exportPath;
        }

        private static async Task<string> ExportZipAsync(IReadOnlyList<ExportItem> selected, string sourceDir, IProgress<double>? progress)
        {
            string exportPath = Path.Combine(FileSystem.CacheDirectory, $"MobilniKucharka_zaloha_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
            if (File.Exists(exportPath)) File.Delete(exportPath);

            int total = Math.Max(selected.Count, 1);

            await Task.Run(() =>
            {
                using var zip = ZipFile.Open(exportPath, ZipArchiveMode.Create);
                int processed = 0;

                foreach (var item in selected)
                {
                    try
                    {
                        if (item.IsPreferences)
                            AddPreferencesEntry(zip);
                        else
                            AddFileEntry(zip, Path.Combine(sourceDir, item.RelativePath), item.RelativePath);
                    }
                    catch (Exception ex)
                    {
                        // Uzamčený/nedostupný soubor přeskočíme, ať export neshodí jeden soubor
                        AppLog.WriteError(AppErrorCodes.BackupExport, "Backup", $"skipped {item.RelativePath}", ex);
                    }

                    processed++;
                    progress?.Report((double)processed / total);
                }
            });

            try
            {
                using var verify = ZipFile.OpenRead(exportPath);
                if (verify.Entries.Count == 0) throw new InvalidDataException("archive is empty");
            }
            catch (Exception ex)
            {
                AppLog.WriteError(AppErrorCodes.BackupExport, "Backup", "created archive failed verification", ex);
                throw new InvalidOperationException($"Export vytvořil poškozený soubor zálohy: {ex.Message}", ex);
            }

            return exportPath;
        }

        // Sdílené čtení, ať nevadí soubor, do kterého se zrovna píše (log.txt, databáze)
        private static void AddFileEntry(ZipArchive zip, string fullPath, string entryName)
        {
            var entry = zip.CreateEntry(entryName.Replace('\\', '/'), CompressionLevel.Optimal);
            using var entryStream = entry.Open();
            using var source = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            source.CopyTo(entryStream);
        }

        // Preference žijí mimo AppDataDirectory, do archivu jdou jako samostatná JSON položka
        private static void AddPreferencesEntry(ZipArchive zip)
        {
            var prefsEntry = zip.CreateEntry(PreferencesBackupService.FileNameInZip);
            using var entryStream = prefsEntry.Open();
            using var writer = new StreamWriter(entryStream);
            writer.Write(PreferencesBackupService.CaptureAsJson());
        }

        public static async Task ImportAsync(string zipFilePath, IProgress<double>? progress = null)
        {
            string targetDir = FileSystem.AppDataDirectory;

            // Staré spojení k DB nesmí přežít přepsání souboru
            await CloseDatabaseAsync();
            DeleteDatabaseSidecars(targetDir);

            await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(zipFilePath);
                int total = Math.Max(zip.Entries.Count, 1);
                int processed = 0;

                foreach (var entry in zip.Entries)
                {
                    // Preferences se nikdy neextrahují jako soubor, rozparsují se rovnou z archivu
                    if (PreferencesBackupService.IsPreferencesEntry(entry.Name))
                    {
                        try
                        {
                            using var entryStream = entry.Open();
                            using var reader = new StreamReader(entryStream);
                            string json = reader.ReadToEnd();
                            PreferencesBackupService.ApplyFromJson(json);
                        }
                        catch (Exception ex)
                        {
                            // Poškozená položka, zbytek dat se obnoví normálně
                            AppLog.WriteError(AppErrorCodes.BackupImport, "Backup", "preferences entry unreadable", ex);
                        }

                        processed++;
                        progress?.Report((double)processed / total);
                        continue;
                    }

                    // Log tohoto zařízení se obnovou nikdy nepřepisuje
                    if (IsLogEntry(entry.FullName))
                    {
                        processed++;
                        progress?.Report((double)processed / total);
                        continue;
                    }

                    if (string.IsNullOrEmpty(entry.Name) || IsExcludedPath(entry.FullName))
                    {
                        processed++;
                        continue;
                    }

                    if (!TryGetDestinationPath(targetDir, entry.FullName, out string destPath))
                    {
                        AppLog.WriteWarn(AppErrorCodes.BackupImport, "Backup", $"unsafe path skipped: {entry.FullName}");
                        processed++;
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

                    try
                    {
                        entry.ExtractToFile(destPath, overwrite: true);
                    }
                    catch (Exception ex)
                    {
                        // Soubor uzamčený systémem/tooling, přeskočíme
                        AppLog.WriteError(AppErrorCodes.BackupImport, "Backup", $"skipped {entry.FullName}", ex);
                    }

                    processed++;
                    progress?.Report((double)processed / total);
                }
            });

            // Během rozbalování se DB mohla znovu otevřít
            await CloseDatabaseAsync();
            AppLog.WriteInfo("Backup", "import done, database connection closed");

            // Až po Task.Run (Preferences už jsou obnovené) a zpátky na UI vlákně
            PreferencesBackupService.ApplyRuntimeSideEffects();
        }

        private static async Task CloseDatabaseAsync()
        {
            try
            {
                await App.Database.CloseAsync();
            }
            catch (Exception ex)
            {
                AppLog.WriteWarn(AppErrorCodes.BackupImport, "Backup", $"db close failed: {ex.GetType().Name}");
            }
        }

        // Zbytky žurnálu staré DB by se přehrály na novou
        private static void DeleteDatabaseSidecars(string directory)
        {
            foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
            {
                try
                {
                    string path = Path.Combine(directory, "kucharka.db3" + suffix);
                    if (File.Exists(path)) File.Delete(path);
                }
                catch (Exception ex)
                {
                    AppLog.WriteWarn(AppErrorCodes.BackupImport, "Backup", $"sidecar delete failed: {ex.GetType().Name}");
                }
            }
        }
    }
}