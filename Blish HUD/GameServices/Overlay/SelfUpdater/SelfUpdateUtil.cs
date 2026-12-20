using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Flurl.Http;
using Humanizer;
using Newtonsoft.Json;

namespace Blish_HUD.Overlay.SelfUpdater {
    internal static class SelfUpdateUtil {

        private static readonly Logger Logger = Logger.GetLogger(typeof(SelfUpdateUtil));

        private const string FILE_UNPACKZIP = "unpack.zip";
        private const string FILE_EXE       = "Blish HUD.exe";
        private const string FILE_EXEBACKUP = FILE_EXE + "__bak";

        private const int RESTART_DELAY       = 3;
        private const int SINGLEPROCESS_DELAY = 10;
        private const int PARENT_EXIT_TIMEOUT = 60000;

        // Files no longer used by Blish HUD which can be removed.
        private static readonly string[] _obsoleteFiles = new[] {
            "Blish HUD.DebugHelper.exe", // Input helper is essentially embedded now.
            "Blish HUD.pdb"              // Symbols are now embedded in the EXE.
        };

        public static (bool UpdateRelevant, bool Succeeded) TryHandleUpdate() {
            string unpackPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), FILE_UNPACKZIP);

            if (!File.Exists(unpackPath)) {
                TryCleanupExecutableBackup();
                return (false, false);
            }

            // Try to make sure we're the only Blish HUD instance running.
            if (!TryWaitForProcessLocks()) {
                Debug.Contingency.NotifyCoreUpdateFailed(Program.OverlayVersion, Strings.GameServices.Debug.ContingencyMessages.CoreUpdateFailed_Description_Timeout);
                return (true, false);
            }

            try {
                ApplyUpdateArchive(unpackPath, replaceExecutable: false);
                DeleteFile(unpackPath);
            } catch (UnauthorizedAccessException) {
                Debug.Contingency.NotifyFileSaveAccessDenied(unpackPath, Strings.GameServices.Debug.ContingencyMessages.FileSaveAccessDenied_Action_ToUpdate);
            } catch (Exception ex) {
                // Implement retry button.
                Debug.Contingency.NotifyCoreUpdateFailed(Program.OverlayVersion, ex);
                return (true, false);
            }

            return (true, true);
        }

        public static int RunElevatedUpdate(ApplicationSettings settings) {
            string executablePath = Application.ExecutablePath;
            string applicationDir   = Path.GetDirectoryName(executablePath);
            string archivePath      = settings.UpdateArchivePath;
            bool   updateSucceeded  = false;

            try {
                if (!SelfUpdateElevation.IsProcessElevated()) {
                    throw new InvalidOperationException("The update helper must be run with administrator permissions.");
                }

                if (string.IsNullOrWhiteSpace(archivePath)) {
                    throw new ArgumentException("No update archive was provided.");
                }

                if (string.IsNullOrWhiteSpace(settings.UpdateChecksum)) {
                    throw new ArgumentException("No update checksum was provided.");
                }

                WaitForParentProcessExit(settings.UpdateWaitPid);

                if (!TryWaitForProcessLocks()) {
                    throw new TimeoutException("Timed out waiting for other Blish HUD instances to close.");
                }

                if (!File.Exists(archivePath)) {
                    throw new FileNotFoundException("The downloaded update archive could not be found.", archivePath);
                }

                VerifyArchiveChecksum(archivePath, settings.UpdateChecksum);
                ApplyUpdateArchive(archivePath, replaceExecutable: true);
                TryDeleteFile(Path.Combine(applicationDir, FILE_UNPACKZIP));
                updateSucceeded = true;
            } catch (Exception ex) {
                Logger.Warn(ex, "The elevated update failed.");
                ShowUpdateHelperError(Strings.GameServices.OverlayService.SelfUpdate_ElevatedUpdateFailed_Title,
                                      string.Format(Strings.GameServices.OverlayService.SelfUpdate_ElevatedUpdateFailed_Description, ex.Message));
            } finally {
                TryDeleteFile(archivePath);
            }

            try {
                string relaunchArguments = DecodeRelaunchArguments(settings.UpdateRelaunchArguments);
                SelfUpdateElevation.Relaunch(executablePath, relaunchArguments, applicationDir, settings.UpdateRelaunchElevated);
            } catch (Exception ex) {
                Logger.Warn(ex, "Failed to relaunch Blish HUD after the elevated update.");
                ShowUpdateHelperError(Strings.GameServices.OverlayService.SelfUpdate_ElevatedUpdate_RelaunchFailed_Title,
                                      Strings.GameServices.OverlayService.SelfUpdate_ElevatedUpdate_RelaunchFailed_Description);
                return 1;
            }

            return updateSucceeded ? 0 : 1;
        }

        private static void WaitForParentProcessExit(int? processId) {
            if (!processId.HasValue || processId.Value <= 0) {
                return;
            }

            try {
                using (Process parentProcess = Process.GetProcessById(processId.Value)) {
                    if (!parentProcess.WaitForExit(PARENT_EXIT_TIMEOUT)) {
                        throw new TimeoutException("Timed out waiting for the previous Blish HUD process to exit.");
                    }
                }
            } catch (ArgumentException) {
                // The previous process has already exited.
            }
        }

        private static void ApplyUpdateArchive(string archivePath, bool replaceExecutable) {
            string applicationDir        = Path.GetDirectoryName(Application.ExecutablePath);
            string executablePath        = Path.Combine(applicationDir, Path.GetFileName(Application.ExecutablePath));
            string executableBackupPath  = Path.Combine(applicationDir, FILE_EXEBACKUP);

            // Remove any old files from old versions
            foreach (string fileName in _obsoleteFiles) {
                DeleteFile(Path.Combine(applicationDir, fileName));
            }

            using (var unpackStream = File.OpenRead(archivePath))
            using (var unpacker = new ZipArchive(unpackStream, ZipArchiveMode.Read)) {
                List<ZipArchiveEntry> entries = GetValidatedFileEntries(unpacker, applicationDir).ToList();

                ZipArchiveEntry executableEntry = entries.FirstOrDefault(entry => string.Equals(entry.Name, FILE_EXE, StringComparison.OrdinalIgnoreCase));

                var rootDirs = entries
                    .Select(entry => entry.FullName.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))
                    .Where(parts => parts.Length > 1)
                    .Select(parts => parts[0])
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var nonExecutableFiles = entries.Where(entry => !ReferenceEquals(entry, executableEntry)).ToList();
                var rootFiles          = nonExecutableFiles.Where(entry => !entry.FullName.Contains("/") && !entry.FullName.Contains("\\")).ToList();

                foreach (string dirName in rootDirs) {
                    DeleteDirectory(Path.Combine(applicationDir, dirName));
                }

                foreach (var file in rootFiles) {
                    DeleteFile(Path.Combine(applicationDir, file.FullName));
                }

                foreach (var file in nonExecutableFiles) {
                    string filePath = Path.Combine(applicationDir, file.FullName);

                    Directory.CreateDirectory(Path.GetDirectoryName(filePath));
                    WithRetry(() => file.ExtractToFile(filePath, true));
                }

                if (replaceExecutable) {
                    if (executableEntry == null) {
                        throw new InvalidDataException($"The update archive did not contain '{FILE_EXE}'.");
                    }

                    DeleteFile(executableBackupPath);

                    bool executableMoved = false;

                    try {
                        WithRetry(() => File.Move(executablePath, executableBackupPath));
                        executableMoved = true;
                        WithRetry(() => executableEntry.ExtractToFile(executablePath, true));
                        executableMoved = false;
                    } catch {
                        if (executableMoved) {
                            try {
                                TryDeleteFile(executablePath);

                                if (File.Exists(executableBackupPath)) {
                                    File.Move(executableBackupPath, executablePath);
                                }
                            } catch (Exception restoreException) {
                                Logger.Warn(restoreException, "Failed to restore the previous Blish HUD executable after a failed update.");
                            }
                        }

                        throw;
                    }
                } else {
                    DeleteFile(executableBackupPath);
                }
            }
        }

        private static IEnumerable<ZipArchiveEntry> GetValidatedFileEntries(ZipArchive archive, string applicationDir) {
            string extractionRoot = Path.GetFullPath(applicationDir);

            if (!extractionRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)) {
                extractionRoot += Path.DirectorySeparatorChar;
            }

            foreach (ZipArchiveEntry entry in archive.Entries) {
                if (string.IsNullOrWhiteSpace(entry.Name)) {
                    continue;
                }

                string normalizedName = entry.FullName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);

                if (Path.IsPathRooted(normalizedName)) {
                    throw new InvalidDataException($"The update archive entry '{entry.FullName}' is rooted outside the installation directory.");
                }

                string destinationPath = Path.GetFullPath(Path.Combine(applicationDir, normalizedName));

                if (!destinationPath.StartsWith(extractionRoot, StringComparison.OrdinalIgnoreCase)) {
                    throw new InvalidDataException($"The update archive entry '{entry.FullName}' resolves outside the installation directory.");
                }

                yield return entry;
            }
        }

        private static void DeleteFile(string filePath) {
            if (!File.Exists(filePath)) {
                return;
            }

            WithRetry(() => {
                File.SetAttributes(filePath, FileAttributes.Normal);
                File.Delete(filePath);
            });
        }

        private static void TryDeleteFile(string filePath) {
            if (string.IsNullOrEmpty(filePath)) {
                return;
            }

            try {
                if (File.Exists(filePath)) {
                    File.SetAttributes(filePath, FileAttributes.Normal);
                    File.Delete(filePath);
                }
            } catch (Exception ex) {
                Logger.Warn(ex, "Failed to delete '{filePath}'.", filePath);
            }
        }

        private static void TryCleanupExecutableBackup() {
            string backupPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), FILE_EXEBACKUP);

            if (!File.Exists(backupPath)) {
                return;
            }

            try {
                WithRetry(() => {
                    File.SetAttributes(backupPath, FileAttributes.Normal);
                    File.Delete(backupPath);
                });
            } catch (Exception ex) {
                Logger.Warn(ex, "Failed to clean up the previous executable backup '{backupPath}'.", backupPath);
            }
        }

        private static void DeleteDirectory(string dirPath) {
            if (!Directory.Exists(dirPath)) {
                return;
            }

            var attributes = File.GetAttributes(dirPath);

            // Clear ReadOnly (and others) so the directory itself can be removed (OneDrive marks them read-only which was causing tons of updates to fail)
            File.SetAttributes(dirPath, FileAttributes.Directory);

            if (attributes.HasFlag(FileAttributes.ReparsePoint)) {
                // Removes symlinks/junctions without following them - OneDrive folders are reparse points too, but fail here and recurse below
                try {
                    Directory.Delete(dirPath, false);
                    return;
                } catch (IOException) { /* Not empty - fall through to a recursive delete */ }
            }

            foreach (string filePath in Directory.EnumerateFiles(dirPath)) {
                DeleteFile(filePath);
            }

            foreach (string subDirPath in Directory.EnumerateDirectories(dirPath)) {
                DeleteDirectory(subDirPath);
            }

            WithRetry(() => Directory.Delete(dirPath, false));
        }

        private static void WithRetry(Action action, int attempts = 5) {
            // Retry a few times on IO failures in case OneDrive or something is holding on too tight
            for (int attempt = 1; ; attempt++) {
                try {
                    action();
                    return;
                } catch (IOException ex) when (attempt < attempts) {
                    Logger.Warn(ex, $"Update file operation failed (attempt {attempt} of {attempts}).  Retrying...");
                    System.Threading.Thread.Sleep(250 * attempt);
                } catch (UnauthorizedAccessException ex) when (attempt < attempts) {
                    Logger.Warn(ex, $"Update file operation was denied (attempt {attempt} of {attempts}).  Retrying...");
                    System.Threading.Thread.Sleep(250 * attempt);
                }
            }
        }

        private static bool TryWaitForProcessLocks(int attempts = SINGLEPROCESS_DELAY) {
            string processName = Path.GetFileNameWithoutExtension(FILE_EXE);

            for (int attempt = 1; ; attempt++) {
                Process[] instances = Process.GetProcessesByName(processName);
                int       others    = instances.Length - 1;

                foreach (var instance in instances) {
                    instance.Dispose();
                }

                if (others <= 0) {
                    return true;
                }

                if (attempt >= attempts) {
                    Logger.Warn($"Gave up waiting on {others} other Blish HUD instance(s) to close.");
                    return false;
                }

                Logger.Warn($"Waiting on {others} other Blish HUD instance(s) to close (attempt {attempt} of {attempts}).  Retrying...");
                System.Threading.Thread.Sleep(1000);
            }
        }

        private static string ComputeFileChecksum(string filePath) {
            using var dataSha256  = SHA256.Create();
            using var unpackFile  = File.OpenRead(filePath);
            byte[]    rawChecksum = dataSha256.ComputeHash(unpackFile);
            return BitConverter.ToString(rawChecksum).Replace("-", string.Empty);
        }

        private static void VerifyArchiveChecksum(string archivePath, string expectedChecksum) {
            string checksum = ComputeFileChecksum(archivePath);

            if (!string.Equals(expectedChecksum, checksum, StringComparison.OrdinalIgnoreCase)) {
                Logger.Warn("Got {actualChecksum} instead of the expected {expectedChecksum} as the checksum!  Aborting!", checksum, expectedChecksum);
                throw new Exception("Update failed!\nDownload was invalid (checksum failed).\nNo changes were made.");
            }

            Logger.Info($"Found the expected checksum '{expectedChecksum}'.");
        }

        private static string EncodeRelaunchArguments() {
            string[] launchArguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
            string   json            = JsonConvert.SerializeObject(launchArguments);
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        }

        private static string DecodeRelaunchArguments(string encodedRelaunchArguments) {
            if (string.IsNullOrEmpty(encodedRelaunchArguments)) {
                return string.Empty;
            }

            try {
                string   json            = Encoding.UTF8.GetString(Convert.FromBase64String(encodedRelaunchArguments));
                string[] launchArguments = JsonConvert.DeserializeObject<string[]>(json) ?? Array.Empty<string>();
                return string.Join(" ", launchArguments.Select(SelfUpdateElevation.QuoteArgument));
            } catch (Exception ex) {
                throw new InvalidDataException("The relaunch arguments for the update helper were invalid.", ex);
            }
        }

        private static void ShowUpdateHelperError(string title, string description) {
            MessageBox.Show(description, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        public static async Task BeginUpdate(CoreVersionManifest coreVersionManifest, IProgress<string> progress = null) {
            // Download the archive
            Logger.Info($"Downloading version v{coreVersionManifest.Version} from {coreVersionManifest.Url}...");
            progress?.Report(string.Format(coreVersionManifest.IsPrerelease 
                                               ? Strings.GameServices.OverlayService.SelfUpdate_Progress_DownloadingPrereleaseArchive
                                               : Strings.GameServices.OverlayService.SelfUpdate_Progress_DownloadingReleaseArchive,
                                           coreVersionManifest.Version));
            string unpackDestination = await coreVersionManifest.Url.DownloadFileAsync(Path.GetDirectoryName(Application.ExecutablePath), FILE_UNPACKZIP);
            Logger.Info($"Finished downloading {unpackDestination}.");

            // Verify the checksum
            progress?.Report(Strings.GameServices.OverlayService.SelfUpdate_Progress_VerifyingChecksum);
            VerifyArchiveChecksum(unpackDestination, coreVersionManifest.Checksum);

            // Extract out the EXE and then restart.
            progress?.Report(Strings.GameServices.OverlayService.SelfUpdate_Progress_ExtractingExecutable);

            string currentPath = Path.GetDirectoryName(Application.ExecutablePath);
            string currentName = Path.GetFileName(Application.ExecutablePath);

            string exeBackupPath = Path.Combine(currentPath, FILE_EXEBACKUP);

            if (File.Exists(exeBackupPath)) {
                File.Delete(exeBackupPath);
            }

            File.Move(Path.Combine(currentPath, currentName), exeBackupPath);

            using (var unpackStream = File.OpenRead(unpackDestination))
            using (var unpacker = new ZipArchive(unpackStream, ZipArchiveMode.Read)) {
                var entries = GetValidatedFileEntries(unpacker, currentPath).ToList();
                var exeEntry = entries.FirstOrDefault(entry => string.Equals(entry.Name, FILE_EXE, StringComparison.OrdinalIgnoreCase));

                if (exeEntry == null) {
                    throw new InvalidDataException($"The update archive did not contain '{FILE_EXE}'.");
                }

                exeEntry.ExtractToFile(Path.Combine(currentPath, currentName), true);
            }

            if (progress != null) {
                for (int i = RESTART_DELAY; i > 0; i--) {
                    progress.Report(string.Format(Strings.GameServices.OverlayService.SelfUpdate_Progress_RestartingIn, TimeSpan.FromSeconds(i).Humanize()));
                    await Task.Delay(1000);
                }

                progress.Report(Strings.GameServices.OverlayService.SelfUpdate_Progress_Restarting);
            }

            GameService.Overlay.Restart();
        }

    }
}
