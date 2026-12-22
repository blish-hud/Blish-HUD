using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Blish_HUD.Overlay.SelfUpdater {
    internal static class SelfUpdateElevation {

        private static readonly Logger Logger = Logger.GetLogger(typeof(SelfUpdateElevation));

        public const int ERROR_CANCELLED = 1223;

        private const string VERB_RUNAS = "runas";

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint TOKEN_DUPLICATE                 = 0x0002;
        private const uint TOKEN_QUERY                     = 0x0008;
        private const uint TOKEN_ADJUST_PRIVILEGES         = 0x0020;
        private const uint TOKEN_ALL_ACCESS                = 0xF01FF;
        private const uint SE_PRIVILEGE_ENABLED            = 0x00000002;
        private const uint LOGON_WITH_PROFILE              = 0x00000001;
        private const uint CREATE_UNICODE_ENVIRONMENT      = 0x00000400;
        private const int  TOKEN_ELEVATION_CLASS           = 20;
        private const int  TOKEN_LINKED_TOKEN_CLASS        = 19;

        private const string SE_DEBUG_PRIVILEGE       = "SeDebugPrivilege";
        private const string SE_IMPERSONATE_PRIVILEGE = "SeImpersonatePrivilege";

        public static bool IsProcessElevated() {
            using (var identity = WindowsIdentity.GetCurrent()) {
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        public static bool IsElevationCanceled(Win32Exception exception) {
            return exception?.NativeErrorCode == ERROR_CANCELLED;
        }

        public static Process StartElevatedUpdateHelper(string archivePath, string checksum, int waitPid, string encodedRelaunchArguments) {
            string applicationPath = System.Windows.Forms.Application.ExecutablePath;
            string workingDirectory = Path.GetDirectoryName(applicationPath);

            var arguments = new List<string> {
                $"--{ApplicationSettings.OPTION_UPDATEHELPER}",
                $"--{ApplicationSettings.OPTION_UPDATEARCHIVE}",
                EncodeOptionValue(archivePath),
                $"--{ApplicationSettings.OPTION_UPDATECHECKSUM}",
                checksum,
                $"--{ApplicationSettings.OPTION_UPDATEWAITPID}",
                waitPid.ToString(CultureInfo.InvariantCulture)
            };

            if (!string.IsNullOrEmpty(encodedRelaunchArguments)) {
                arguments.Add($"--{ApplicationSettings.OPTION_UPDATERELAUNCHARGS}");
                arguments.Add(encodedRelaunchArguments);
            }

            var startInfo = new ProcessStartInfo {
                FileName         = applicationPath,
                Arguments        = string.Join(" ", arguments),
                WorkingDirectory = workingDirectory,
                UseShellExecute  = true,
                Verb             = VERB_RUNAS
            };

            return Process.Start(startInfo);
        }

        public static void Relaunch(string executablePath, string arguments, string workingDirectory) {
            RelaunchDeElevated(executablePath, arguments ?? string.Empty, workingDirectory);
        }

        private static void RelaunchDeElevated(string executablePath, string arguments, string workingDirectory) {
            string commandLine = QuoteArgument(executablePath) + (string.IsNullOrEmpty(arguments) ? string.Empty : " " + arguments);
            int    sessionId   = Process.GetCurrentProcess().SessionId;

            TryEnablePrivilege(SE_IMPERSONATE_PRIVILEGE);

            // Try to use the desktop shell's token so the relaunched process keeps the
            // same (non-elevated) privileges as the process that initiated the update.
            if (TryLaunchWithShellToken(commandLine, executablePath, workingDirectory, sessionId)) {
                return;
            }

            // Fall back to our own linked (non-elevated) token when running under the same user.
            if (TryLaunchWithLinkedToken(commandLine, executablePath, workingDirectory)) {
                return;
            }

            // Last resort: let explorer.exe (which normally runs non-elevated) launch the app.
            Logger.Warn("Falling back to explorer.exe to relaunch Blish HUD without elevation.");

            string explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo {
                FileName         = explorerPath,
                Arguments        = commandLine,
                WorkingDirectory = workingDirectory,
                UseShellExecute  = false
            })?.Dispose();
        }

        private static bool TryLaunchWithShellToken(string commandLine, string executablePath, string workingDirectory, int sessionId) {
            Process[] explorers = Process.GetProcessesByName("explorer");

            try {
                foreach (Process explorer in explorers.Where(process => process.SessionId == sessionId)) {
                    try {
                        if (TryCreateProcessWithProcessToken(explorer.Id, commandLine, executablePath, workingDirectory, out Exception launchException)) {
                            return true;
                        }

                        if (launchException != null) {
                            Logger.Warn(launchException, "Failed to relaunch Blish HUD using the shell token from explorer process {pid}.", explorer.Id);
                        }
                    } catch (Exception ex) {
                        Logger.Warn(ex, "Failed to use explorer process {pid} for the Blish HUD relaunch.", explorer.Id);
                    }
                }
            } finally {
                foreach (Process explorer in explorers) {
                    explorer.Dispose();
                }
            }

            return false;
        }

        private static bool TryCreateProcessWithProcessToken(int processId, string commandLine, string executablePath, string workingDirectory, out Exception failure) {
            failure = null;

            IntPtr processHandle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);

            if (processHandle == IntPtr.Zero) {
                TryEnablePrivilege(SE_DEBUG_PRIVILEGE);
                processHandle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            }

            if (processHandle == IntPtr.Zero) {
                failure = new Win32Exception(Marshal.GetLastWin32Error());
                return false;
            }

            IntPtr tokenHandle        = IntPtr.Zero;
            IntPtr primaryTokenHandle = IntPtr.Zero;

            try {
                if (!OpenProcessToken(processHandle, TOKEN_DUPLICATE | TOKEN_QUERY, out tokenHandle)) {
                    failure = new Win32Exception(Marshal.GetLastWin32Error());
                    return false;
                }

                if (IsTokenElevated(tokenHandle)) {
                    // We want the non-elevated desktop shell token, not an elevated one.
                    return false;
                }

                if (!DuplicateTokenEx(tokenHandle, TOKEN_ALL_ACCESS, IntPtr.Zero, SecurityImpersonationLevel.SecurityImpersonation, TokenType.TokenPrimary, out primaryTokenHandle)) {
                    failure = new Win32Exception(Marshal.GetLastWin32Error());
                    return false;
                }

                return TryCreateProcessWithToken(primaryTokenHandle, commandLine, executablePath, workingDirectory, out failure);
            } finally {
                if (primaryTokenHandle != IntPtr.Zero) CloseHandle(primaryTokenHandle);
                if (tokenHandle != IntPtr.Zero) CloseHandle(tokenHandle);
                CloseHandle(processHandle);
            }
        }

        private static bool TryLaunchWithLinkedToken(string commandLine, string executablePath, string workingDirectory) {
            IntPtr currentToken = IntPtr.Zero;
            IntPtr linkedToken  = IntPtr.Zero;

            try {
                if (!OpenProcessToken(GetCurrentProcess(), TOKEN_DUPLICATE | TOKEN_QUERY, out currentToken)) {
                    return false;
                }

                linkedToken = GetLinkedToken(currentToken);

                if (linkedToken == IntPtr.Zero || IsTokenElevated(linkedToken)) {
                    return false;
                }

                if (!DuplicateTokenEx(linkedToken, TOKEN_ALL_ACCESS, IntPtr.Zero, SecurityImpersonationLevel.SecurityImpersonation, TokenType.TokenPrimary, out IntPtr primaryToken)) {
                    return false;
                }

                try {
                    return TryCreateProcessWithToken(primaryToken, commandLine, executablePath, workingDirectory, out Exception failure);
                } finally {
                    CloseHandle(primaryToken);
                }
            } catch (Exception ex) {
                Logger.Warn(ex, "Failed to relaunch Blish HUD using the process linked token.");
                return false;
            } finally {
                if (linkedToken != IntPtr.Zero) CloseHandle(linkedToken);
                if (currentToken != IntPtr.Zero) CloseHandle(currentToken);
            }
        }

        private static IntPtr GetLinkedToken(IntPtr token) {
            int   size   = Marshal.SizeOf(typeof(TOKEN_LINKED_TOKEN));
            IntPtr buffer = Marshal.AllocHGlobal(size);

            try {
                if (!GetTokenInformation(token, TOKEN_LINKED_TOKEN_CLASS, buffer, size, out _)) {
                    return IntPtr.Zero;
                }

                var linkedToken = Marshal.PtrToStructure<TOKEN_LINKED_TOKEN>(buffer);
                return linkedToken.LinkedToken;
            } finally {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static bool TryCreateProcessWithToken(IntPtr token, string commandLine, string executablePath, string workingDirectory, out Exception failure) {
            failure = null;

            var startupInfo = new STARTUPINFO {
                cb = Marshal.SizeOf(typeof(STARTUPINFO))
            };

            IntPtr environmentBlock = IntPtr.Zero;
            bool   hasEnvironment   = CreateEnvironmentBlock(out environmentBlock, token, false);

            try {
                if (!CreateProcessWithTokenW(token,
                                             LOGON_WITH_PROFILE,
                                             executablePath,
                                             new StringBuilder(commandLine),
                                             CREATE_UNICODE_ENVIRONMENT,
                                             hasEnvironment ? environmentBlock : IntPtr.Zero,
                                             workingDirectory,
                                             ref startupInfo,
                                             out PROCESS_INFORMATION processInformation)) {
                    failure = new Win32Exception(Marshal.GetLastWin32Error());
                    return false;
                }

                CloseHandle(processInformation.hThread);
                CloseHandle(processInformation.hProcess);
                return true;
            } finally {
                if (hasEnvironment && environmentBlock != IntPtr.Zero) {
                    DestroyEnvironmentBlock(environmentBlock);
                }
            }
        }

        private static bool IsTokenElevated(IntPtr token) {
            int    size   = sizeof(int);
            IntPtr buffer = Marshal.AllocHGlobal(size);

            try {
                if (GetTokenInformation(token, TOKEN_ELEVATION_CLASS, buffer, size, out _)) {
                    return Marshal.ReadInt32(buffer) != 0;
                }

                return false;
            } finally {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private static void TryEnablePrivilege(string privilegeName) {
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out IntPtr token)) {
                return;
            }

            try {
                if (!LookupPrivilegeValue(null, privilegeName, out LUID luid)) {
                    return;
                }

                var privileges = new TOKEN_PRIVILEGES {
                    PrivilegeCount = 1,
                    Luid           = luid,
                    Attributes     = SE_PRIVILEGE_ENABLED
                };

                AdjustTokenPrivileges(token, false, ref privileges, Marshal.SizeOf(typeof(TOKEN_PRIVILEGES)), IntPtr.Zero, IntPtr.Zero);
            } finally {
                CloseHandle(token);
            }
        }

        internal static string EncodeOptionValue(string value) {
            return Base64UrlEncode(Encoding.UTF8.GetBytes(value ?? string.Empty));
        }

        internal static string DecodeOptionValue(string encodedValue) {
            return Encoding.UTF8.GetString(Base64UrlDecode(encodedValue ?? string.Empty));
        }

        private static string Base64UrlEncode(byte[] bytes) {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static byte[] Base64UrlDecode(string value) {
            string base64 = value.Replace('-', '+').Replace('_', '/');

            switch (base64.Length % 4) {
                case 2:
                    base64 += "==";
                    break;
                case 3:
                    base64 += "=";
                    break;
            }

            return Convert.FromBase64String(base64);
        }

        public static string QuoteArgument(string argument) {
            if (string.IsNullOrEmpty(argument)) {
                return "\"\"";
            }

            if (argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) {
                return argument;
            }

            var builder    = new StringBuilder();
            int backslashes = 0;

            builder.Append('"');

            foreach (char character in argument) {
                if (character == '\\') {
                    backslashes++;
                } else if (character == '"') {
                    builder.Append('\\', backslashes * 2 + 1);
                    builder.Append('"');
                    backslashes = 0;
                } else {
                    if (backslashes > 0) {
                        builder.Append('\\', backslashes);
                        backslashes = 0;
                    }

                    builder.Append(character);
                }
            }

            if (backslashes > 0) {
                builder.Append('\\', backslashes * 2);
            }

            builder.Append('"');

            return builder.ToString();
        }

        private enum SecurityImpersonationLevel {
            SecurityAnonymous = 0,
            SecurityIdentification = 1,
            SecurityImpersonation = 2,
            SecurityDelegation = 3
        }

        private enum TokenType {
            TokenPrimary = 1,
            TokenImpersonation = 2
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID {
            public uint LowPart;
            public int  HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_PRIVILEGES {
            public uint PrivilegeCount;
            public LUID Luid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_LINKED_TOKEN {
            public IntPtr LinkedToken;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO {
            public int    cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int    dwX;
            public int    dwY;
            public int    dwXSize;
            public int    dwYSize;
            public int    dwXCountChars;
            public int    dwYCountChars;
            public int    dwFillAttribute;
            public int    dwFlags;
            public short  wShowWindow;
            public short  cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int    dwProcessId;
            public int    dwThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(IntPtr existingTokenHandle, uint desiredAccess, IntPtr tokenAttributes, SecurityImpersonationLevel impersonationLevel, TokenType tokenType, out IntPtr newTokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool LookupPrivilegeValue(string systemName, string name, out LUID luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges, ref TOKEN_PRIVILEGES newState, int bufferLength, IntPtr previousState, IntPtr returnLength);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string applicationName, StringBuilder commandLine, uint creationFlags, IntPtr environment, string currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);

        [DllImport("userenv.dll", SetLastError = true)]
        private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);

        [DllImport("userenv.dll", SetLastError = true)]
        private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    }
}
