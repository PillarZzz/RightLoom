using System;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;

namespace RightLoom
{
    internal static class AppPaths
    {
        internal static string LocalData
        {
            get
            {
                return Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            }
        }

        internal static string Data
        {
            get
            {
                return Resolve(AppDomain.CurrentDomain.BaseDirectory, LocalData, Environment.GetEnvironmentVariable("RIGHTLOOM_DATA_DIR"));
            }
        }

        internal static string Resolve(string directory, string local, string replacement)
        {
            if (!String.IsNullOrWhiteSpace(replacement))
                return Path.GetFullPath(replacement);
            if (File.Exists(Path.Combine(directory, "portable.mode")))
                return Path.Combine(directory, "data");
            return Path.Combine(local, App.EnglishName);
        }

        internal static string Sid
        {
            get
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                    return identity.User.Value;
            }
        }
    }

    internal static class AtomicJson
    {
        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        }

        internal static T Read<T>(string file) where T : new()
        {
            try
            {
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                    return Serializer().Deserialize<T>(reader.ReadToEnd());
            }
            catch (FileNotFoundException)
            {
                return new T();
            }
            catch (DirectoryNotFoundException)
            {
                return new T();
            }
        }

        internal static void Save<T>(string file, T data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string staging = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(Serializer().Serialize(data));
                using (FileStream stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(file))
                    File.Replace(staging, file, null);
                else
                    File.Move(staging, file);
            }
            finally
            {
                File.Delete(staging);
            }
        }
    }
}
