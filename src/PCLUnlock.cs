using System;
using System.IO;
using System.Reflection;
using System.Threading;

namespace PCLUnlock
{
    /// <summary>
    /// PCL2 下载解锁插件（.NET Framework AppDomainManager 注入）。
    /// 启动时由同目录的 "Plain Craft Launcher 2.exe.config" 指示 CLR 先加载本程序集；
    /// 主程序集加载完成后，把 PCL.ModSecret.HasDeveloperKey 背后的静态缓存字段强行置为 true，
    /// 从而解除 PCL2 从 2.99.0.0 起加入的下载通道限制。
    /// 不修改 PCL2.exe，不依赖任何版本特有的开发者密钥。
    /// </summary>
    public class PluginDomainManager : AppDomainManager
    {
        private static string _exeName;

        public override void InitializeNewDomain(AppDomainSetup appDomainInfo)
        {
            base.InitializeNewDomain(appDomainInfo);
            try
            {
                _exeName = Path.GetFileNameWithoutExtension(appDomainInfo.ApplicationName);
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            }
            catch { }
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            try
            {
                Assembly asm = args.LoadedAssembly;
                if (asm == null) return;
                if (!string.Equals(asm.GetName().Name, _exeName, StringComparison.OrdinalIgnoreCase)) return;

                Thread t = new Thread(Worker);
                t.IsBackground = true;
                t.Name = "PCLUnlock";
                t.Start();
            }
            catch { }
        }

        private static void Worker()
        {
            try
            {
                for (int attempt = 0; attempt < 200; attempt++)
                {
                    try
                    {
                        Assembly entry = Assembly.GetEntryAssembly();
                        if (entry != null && TryPatch(entry))
                        {
                            Log("ok: HasDeveloperKey -> true");
                            return;
                        }
                    }
                    catch { }
                    Thread.Sleep(10);
                }
                Log("fail: HasDeveloperKey not located");
            }
            catch { }
        }

        private static bool TryPatch(Assembly asm)
        {
            Type secret = asm.GetType("PCL.ModSecret", false) ?? FindSecretType(asm);
            if (secret == null) return false;

            BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            FieldInfo resultField = null;
            FieldInfo initField = null;
            FieldInfo[] fields = secret.GetFields(all);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo f = fields[i];
                if (f.Name.IndexOf("HasDeveloperKey", StringComparison.Ordinal) < 0) continue;
                if (f.FieldType == typeof(bool) && resultField == null) resultField = f;
                if (f.FieldType.Name == "StaticLocalInitFlag") initField = f;
            }

            if (resultField != null && !resultField.IsLiteral)
            {
                // VB 的 Static 局部变量由 StaticLocalInitFlag 保护：State=0 未初始化，1 已初始化。
                // 先把结果写成 true，再把状态标记为“已初始化”，于是下次访问直接返回缓存值 true。
                if (initField != null)
                {
                    object flag = initField.GetValue(null);
                    if (flag == null)
                    {
                        flag = Activator.CreateInstance(initField.FieldType, true);
                        initField.SetValue(null, flag);
                    }
                    FieldInfo state = initField.FieldType.GetField("State", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (state != null)
                        state.SetValue(flag, Convert.ChangeType(1, state.FieldType));
                }
                resultField.SetValue(null, true);
                return true;
            }
            return false;
        }

        private static Type FindSecretType(Assembly asm)
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types; }
            if (types == null) return null;
            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t == null) continue;
                try
                {
                    PropertyInfo p = t.GetProperty("HasDeveloperKey",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (p != null && p.PropertyType == typeof(bool)) return t;
                    FieldInfo f = t.GetField("HasDeveloperKey",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (f != null && f.FieldType == typeof(bool)) return t;
                }
                catch { }
            }
            return null;
        }

        private static void Log(string s)
        {
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PCL");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "pclunlock.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + s + "\r\n");
            }
            catch { }
        }
    }
}
