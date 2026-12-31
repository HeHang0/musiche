using Microsoft.Win32;
using Microsoft.WindowsAPICodePack.Shell;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Musiche.Utils
{
    internal static class AppIdentity
    {
        private const string Id = "Musiche";
        private const string Name = "音乐和";

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

        internal static void Register()
        {
            try
            {
                Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(Id));
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                string icon = Path.Combine(File.DataPath, "logo.ico");
                using (var output = System.IO.File.Create(icon))
                    Properties.Resources.logo.Save(output);

                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + Id))
                {
                    key.SetValue("DisplayName", Name);
                    key.SetValue("IconUri", icon);
                }

                // The shell resolves an unpackaged media session through its Start menu link.
                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string path = Path.Combine(programs, "Musiche.lnk");
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic link = shell.CreateShortcut(path);
                if (!string.Equals(link.TargetPath, exe, StringComparison.OrdinalIgnoreCase) ||
                    link.IconLocation != icon + ",0" || link.Description != Name)
                {
                    link.TargetPath = exe;
                    link.WorkingDirectory = Path.GetDirectoryName(exe);
                    link.IconLocation = icon + ",0";
                    link.Description = Name;
                    link.Save();
                }
                using (var shortcut = ShellObject.FromParsingName(path))
                {
                    var appId = shortcut.Properties.System.AppUserModel.ID;
                    if (appId.Value != Id) appId.Value = Id;
                }
            }
            catch (Exception ex)
            {
                Logger.Logger.Error("Register application identity", ex);
            }
        }
    }
}
