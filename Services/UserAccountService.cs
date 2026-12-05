using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClassicControlPanel.Models;

namespace ClassicControlPanel.Services
{
    public sealed class LocalAccount
    {
        public string Name { get; set; }
        public string FullName { get; set; }
        public bool IsAdministrator { get; set; }
        public bool IsDisabled { get; set; }
        public bool IsCurrent { get; set; }
        public bool IsMicrosoftAccount { get; set; }
        public uint Rid { get; set; }
        public bool IsGuest => Rid == 501;
        /// <summary>Service accounts Windows 7 keeps off its account lists (HomeGroupUser$, SpecialAccounts\UserList = 0).</summary>
        public bool IsHidden { get; set; }
        public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? Name : FullName;
        public string TypeText => IsAdministrator ? "Administrator" : "Standard user";
    }

    /// <summary>
    /// Local user accounts through netapi32 (the same APIs the Windows 7 User Accounts page uses).
    /// Reading and changing your own password run in-process; everything else needs an administrator and
    /// runs through UacHelper (see UacHelper.Execute "user_*"). Passwords are never put on a command line.
    /// </summary>
    public static class UserAccountService
    {
        private const int NERR_Success = 0, ERROR_MORE_DATA = 234, ERROR_MEMBER_IN_ALIAS = 1378, ERROR_MEMBER_NOT_IN_ALIAS = 1377;
        private const uint UF_SCRIPT = 0x0001, UF_ACCOUNTDISABLE = 0x0002, UF_NORMAL_ACCOUNT = 0x0200, UF_DONT_EXPIRE_PASSWD = 0x10000;
        private const int FILTER_NORMAL_ACCOUNT = 0x0002, LG_INCLUDE_INDIRECT = 0x0001, MAX_PREFERRED_LENGTH = -1, USER_PRIV_USER = 1;

        private static readonly Regex ValidName = new Regex(@"^[^""/\\\[\]:;|=,+*?<>@]{1,20}$");

        public static string AdministratorsGroup => GroupName("S-1-5-32-544");
        public static string UsersGroup => GroupName("S-1-5-32-545");

        private static string GroupName(string sid)
        {
            string full = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
            int slash = full.IndexOf('\\');
            return slash < 0 ? full : full.Substring(slash + 1);
        }

        /// <summary>The signed-in user's SAM name when it is a local account on this computer, else null (domain accounts).</summary>
        public static string CurrentLocalUserName
        {
            get
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    string name = id.Name ?? string.Empty;
                    int slash = name.IndexOf('\\');
                    if (slash < 0) return null;
                    return string.Equals(name.Substring(0, slash), Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                        ? name.Substring(slash + 1) : null;
                }
            }
        }

        public static bool IsValidUserName(string name) =>
            !string.IsNullOrWhiteSpace(name) && ValidName.IsMatch(name) && name.Trim('.', ' ').Length > 0;

        // =====================================================================================
        //  Read
        // =====================================================================================

        public static List<LocalAccount> GetAccounts()
        {
            string current = CurrentLocalUserName;
            var list = new List<LocalAccount>();
            int resume = 0, status;
            do
            {
                status = NativeMethods.NetUserEnum(null, 20, FILTER_NORMAL_ACCOUNT, out IntPtr buffer, MAX_PREFERRED_LENGTH, out int read, out _, ref resume);
                if (status != NERR_Success && status != ERROR_MORE_DATA) throw new Win32Exception(status);
                try
                {
                    int size = Marshal.SizeOf(typeof(NativeMethods.USER_INFO_20));
                    for (int i = 0; i < read; i++)
                    {
                        var u = (NativeMethods.USER_INFO_20)Marshal.PtrToStructure(buffer + i * size, typeof(NativeMethods.USER_INFO_20));
                        string name = Marshal.PtrToStringUni(u.usri20_name);
                        list.Add(new LocalAccount
                        {
                            Name = name,
                            FullName = Marshal.PtrToStringUni(u.usri20_full_name),
                            IsDisabled = (u.usri20_flags & UF_ACCOUNTDISABLE) != 0,
                            Rid = u.usri20_user_id,
                            IsCurrent = string.Equals(name, current, StringComparison.OrdinalIgnoreCase)
                        });
                    }
                }
                finally { if (buffer != IntPtr.Zero) NativeMethods.NetApiBufferFree(buffer); }
            } while (status == ERROR_MORE_DATA);

            string admins = AdministratorsGroup;
            var hidden = HiddenAccountNames();
            foreach (var account in list)
            {
                account.IsAdministrator = LocalGroupsOf(account.Name).Contains(admins, StringComparer.OrdinalIgnoreCase);
                account.IsMicrosoftAccount = IsInternetIdentity(account.Name);
                account.IsHidden = account.Name.EndsWith("$", StringComparison.Ordinal) || hidden.Contains(account.Name);
            }
            return list.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Accounts hidden from the Welcome screen and account lists (value 0 under SpecialAccounts\UserList).</summary>
        private static HashSet<string> HiddenAccountNames()
        {
            const string path = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon\SpecialAccounts\UserList";
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var view = RegistryService.NativeView;
            foreach (string name in RegistryService.GetValueNames(Microsoft.Win32.RegistryHive.LocalMachine, path, view))
            {
                object value = RegistryService.ReadValue(Microsoft.Win32.RegistryHive.LocalMachine, path, name, view);
                if (value is int flag && flag == 0) names.Add(name);
            }
            return names;
        }

        public static LocalAccount GetCurrent() =>
            CurrentLocalUserName == null ? null : GetAccounts().FirstOrDefault(a => a.IsCurrent);

        private static List<string> LocalGroupsOf(string user)
        {
            var groups = new List<string>();
            if (NativeMethods.NetUserGetLocalGroups(null, user, 0, LG_INCLUDE_INDIRECT, out IntPtr buffer, MAX_PREFERRED_LENGTH, out int read, out _) != NERR_Success)
                return groups;
            try
            {
                for (int i = 0; i < read; i++)
                    groups.Add(Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, i * IntPtr.Size)));
            }
            finally { NativeMethods.NetApiBufferFree(buffer); }
            return groups;
        }

        /// <summary>Windows 8+: a local account connected to a Microsoft account (its password and name belong to the Microsoft account).</summary>
        private static bool IsInternetIdentity(string user)
        {
            if (!CapabilityProbe.IsWindows8OrLater) return false;
            if (NativeMethods.NetUserGetInfo(null, user, 24, out IntPtr buffer) != NERR_Success) return false;
            try { return ((NativeMethods.USER_INFO_24)Marshal.PtrToStructure(buffer, typeof(NativeMethods.USER_INFO_24))).usri24_internet_identity != 0; }
            finally { NativeMethods.NetApiBufferFree(buffer); }
        }

        /// <summary>The user's account picture as a frozen image (Windows copies it to a temporary bitmap), or null.</summary>
        public static ImageSource GetPicture(string user)
        {
            string path = Win32Interop.GetUserPicturePath(user);
            if (path == null) return null;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                image.UriSource = new Uri(path);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is IOException || ex is NotSupportedException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        // =====================================================================================
        //  Write
        // =====================================================================================

        /// <summary>Changes the signed-in user's own password (no administrator rights needed). Empty strings mean "no password".</summary>
        public static void ChangeOwnPassword(string oldPassword, string newPassword)
        {
            string user = CurrentLocalUserName ?? throw new InvalidOperationException("Only local accounts can be changed here.");
            int status = NativeMethods.NetUserChangePassword(null, user, oldPassword ?? string.Empty, newPassword ?? string.Empty);
            if (status == 86) throw new InvalidOperationException("The current password is not correct.");
            if (status == 2245) throw new InvalidOperationException("The new password does not meet the password policy requirements (length, complexity or history).");
            if (status != NERR_Success) throw new Win32Exception(status);
        }

        /// <summary>Sets another account's password. Administrator only; called in-process when this app is elevated.</summary>
        public static void SetPassword(string user, string password)
        {
            RequireName(user);
            var info = new NativeMethods.USER_INFO_1003 { usri1003_password = password ?? string.Empty };
            int status = NativeMethods.NetUserSetPassword(null, user, 1003, ref info, out _);
            if (status == 2245) throw new InvalidOperationException("The password does not meet the password policy requirements (length, complexity or history).");
            if (status != NERR_Success) throw new Win32Exception(status);
        }

        public static void SetFullName(string user, string fullName)
        {
            RequireName(user);
            if (fullName == null || fullName.Length > 256 || fullName.Any(char.IsControl)) throw new InvalidOperationException("Invalid name.");
            var info = new NativeMethods.USER_INFO_1011 { usri1011_full_name = fullName };
            int status = NativeMethods.NetUserSetInfo(null, user, 1011, ref info, out _);
            if (status != NERR_Success) throw new Win32Exception(status);
        }

        public static void SetAdministrator(string user, bool administrator)
        {
            RequireName(user);
            var member = new NativeMethods.LOCALGROUP_MEMBERS_INFO_3 { lgrmi3_domainandname = Environment.MachineName + "\\" + user };
            if (administrator)
            {
                int status = NativeMethods.NetLocalGroupAddMembers(null, AdministratorsGroup, 3, ref member, 1);
                if (status != NERR_Success && status != ERROR_MEMBER_IN_ALIAS) throw new Win32Exception(status);
            }
            else
            {
                EnsureAnotherAdministrator(user);
                int status = NativeMethods.NetLocalGroupDelMembers(null, AdministratorsGroup, 3, ref member, 1);
                if (status != NERR_Success && status != ERROR_MEMBER_NOT_IN_ALIAS) throw new Win32Exception(status);
                // Standard users belong to Users (Windows 7 does the same when it demotes an account).
                status = NativeMethods.NetLocalGroupAddMembers(null, UsersGroup, 3, ref member, 1);
                if (status != NERR_Success && status != ERROR_MEMBER_IN_ALIAS) throw new Win32Exception(status);
            }
        }

        /// <summary>Creates a local account without a password, like Windows 7's "Create New Account".</summary>
        public static void CreateAccount(string user, bool administrator)
        {
            RequireName(user);
            var info = new NativeMethods.USER_INFO_1
            {
                usri1_name = user,
                usri1_password = string.Empty,
                usri1_priv = USER_PRIV_USER,
                usri1_flags = UF_SCRIPT | UF_NORMAL_ACCOUNT | UF_DONT_EXPIRE_PASSWD
            };
            int status = NativeMethods.NetUserAdd(null, 1, ref info, out _);
            if (status == 2224) throw new InvalidOperationException("An account named " + user + " already exists.");
            if (status == 2245) throw new InvalidOperationException("Windows requires a password for new accounts on this computer (password policy). Create the account with Advanced user account management.");
            if (status != NERR_Success) throw new Win32Exception(status);

            var member = new NativeMethods.LOCALGROUP_MEMBERS_INFO_3 { lgrmi3_domainandname = Environment.MachineName + "\\" + user };
            status = NativeMethods.NetLocalGroupAddMembers(null, administrator ? AdministratorsGroup : UsersGroup, 3, ref member, 1);
            if (status != NERR_Success && status != ERROR_MEMBER_IN_ALIAS) throw new Win32Exception(status);
        }

        /// <summary>Deletes an account. Its profile folder (documents, desktop...) stays on disk.</summary>
        public static void DeleteAccount(string user)
        {
            RequireName(user);
            if (string.Equals(user, CurrentLocalUserName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("You cannot delete the account you are signed in with.");
            if (LocalGroupsOf(user).Contains(AdministratorsGroup, StringComparer.OrdinalIgnoreCase)) EnsureAnotherAdministrator(user);
            int status = NativeMethods.NetUserDel(null, user);
            if (status != NERR_Success) throw new Win32Exception(status);
        }

        /// <summary>Windows 7 refuses to leave a computer without an enabled administrator account.</summary>
        public static void EnsureAnotherAdministrator(string user)
        {
            bool another = GetAccounts().Any(a => a.IsAdministrator && !a.IsDisabled && !string.Equals(a.Name, user, StringComparison.OrdinalIgnoreCase));
            if (!another) throw new InvalidOperationException("At least one administrator account must remain on this computer.");
        }

        private static void RequireName(string user)
        {
            if (!IsValidUserName(user)) throw new InvalidOperationException("Invalid user name.");
        }
    }
}
