// Command-line build of the mod, without the ModTools window.
// Reproduces ModBuilderWindowBase.CompleteAndSaveMod (ModTools 2022.3.62f3), replacing the
// SaveFilePanel with a path received in -modOut. The internal steps are called by
// reflection so the editor does not need a compiled reference to the ModTools editor DLLs.
//
// Usage:
//   Unity.exe -batchmode -nographics -projectPath <proj> -executeMethod JunoControl2Ponte.Build.BuildCli.Build
//             -modOut <file.sr2-mod> [-modPlatform Windows|MacOS|Standalone] -logFile <log>
namespace JunoControl2Ponte.Build
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using UnityEditor;
    using UnityEngine;

    public static class BuildCli
    {
        private const string ModName = "JunoControl2Ponte";
        private const string ModAuthor = "Stipp";
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        public static void Build()
        {
            int exitCode = 1;
            try
            {
                string modOut = Arg("-modOut") ?? throw new ArgumentException("Missing -modOut argument.");
                string platformName = Arg("-modPlatform") ?? "Windows";
                Run(Path.GetFullPath(modOut), platformName);
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("BUILDCLI FAILED: " + Unwrap(ex));
            }
            EditorApplication.Exit(exitCode);
        }

        private static void Run(string modOut, string platformName)
        {
            Type windowType = FindType("ModApi.Editor.ModBuilderWindow");
            Type platformType = FindType("Jundroo.ModTools.Core.ModTargetPlatform");
            object platform = Enum.Parse(platformType, platformName);

            // The window initializes (OnEnable) and loads or creates Assets/ModData.asset.
            var window = (EditorWindow)ScriptableObject.CreateInstance(windowType);
            try
            {
                var data = (UnityEngine.Object)GetProp(window, "Data");
                ApplyModInfo(data);

                if (!(bool)GetField(window, "_modInWork"))
                {
                    Debug.Log("BUILDCLI: first mod setup (StartCreatingMod)");
                    Call(window, "StartCreatingMod");
                }

                Validate(data, "ValidateModName", new object[] { false });
                Validate(data, "ValidateAuthorName", null);
                Validate(data, "ValidateVersionNumber", null);

                Call(window, "OnCompleteAndSaveStarted");
                SetField(window, "_buildId", Guid.NewGuid());

                BuildTarget[] targets;
                switch (platformName)
                {
                    case "Windows": targets = new[] { BuildTarget.StandaloneWindows64 }; break;
                    case "MacOS": targets = new[] { BuildTarget.StandaloneOSX }; break;
                    case "Standalone": targets = new[] { BuildTarget.StandaloneWindows64, BuildTarget.StandaloneOSX }; break;
                    default: throw new NotSupportedException("Unsupported platform: " + platformName);
                }

                string ext = (string)Call(window, "GetModFileExtension", platform);
                string bundlePath = Path.Combine("ModAssetBundles", ModName + "." + ext);
                Debug.Log("BUILDCLI: building asset bundles for " + string.Join(", ", targets));
                if (!(bool)Call(window, "BuildAssetBundles", bundlePath, targets, false))
                {
                    throw new Exception("BuildAssetBundles returned false.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(modOut));
                Call(window, "SaveMod", bundlePath, modOut, platform);
                string infoPath = modOut.Remove(modOut.LastIndexOf('.') + 1) + ext + "-info";
                File.WriteAllText(infoPath, ModName);

                var size = new FileInfo(modOut).Length;
                if (size == 0) throw new Exception("Generated mod file is 0 bytes: " + modOut);
                Debug.Log("BUILDCLI OK: " + modOut + " (" + size + " bytes)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        private static void ApplyModInfo(UnityEngine.Object data)
        {
            var so = new SerializedObject(data);
            SetString(so, "_name", ModName);
            SetString(so, "_author", ModAuthor);
            SetString(so, "_description", "UDP telemetry and command bridge for an external controller (JC2P v14).");
            SetInt(so, "_versionMajor", 1);
            SetInt(so, "_versionMinor", 1);
            // The bridge DLL only.
            var asm = so.FindProperty("_assemblies") ?? throw new Exception("ModData field not found: _assemblies");
            asm.arraySize = 1;
            asm.GetArrayElementAtIndex(0).stringValue = ModName + ".dll";
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
        }

        private static void SetString(SerializedObject so, string name, string value)
        {
            var p = so.FindProperty(name) ?? throw new Exception("ModData field not found: " + name);
            p.stringValue = value;
        }

        private static void SetInt(SerializedObject so, string name, int value)
        {
            var p = so.FindProperty(name) ?? throw new Exception("ModData field not found: " + name);
            p.intValue = value;
        }

        private static void Validate(object data, string method, object[] args)
        {
            var mi = data.GetType().GetMethods(Any).FirstOrDefault(m => m.Name == method && m.GetParameters().Length == (args?.Length ?? 0))
                     ?? throw new MissingMethodException(data.GetType().FullName, method);
            if (!(bool)mi.Invoke(data, args)) throw new Exception("ModData validation failed: " + method);
        }

        private static Type FindType(string fullName)
        {
            return AppDomain.CurrentDomain.GetAssemblies()
                       .Select(a => a.GetType(fullName, false))
                       .FirstOrDefault(t => t != null)
                   ?? throw new TypeLoadException("Type not found: " + fullName);
        }

        private static object Call(object target, string name, params object[] args)
        {
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                var mi = t.GetMethods(Any | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == args.Length
                        && m.GetParameters().Select((p, i) => args[i] == null || p.ParameterType.IsInstanceOfType(args[i])).All(ok => ok));
                if (mi != null) return mi.Invoke(target, args);
            }
            throw new MissingMethodException(target.GetType().FullName, name);
        }

        private static object GetProp(object target, string name)
        {
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                var pi = t.GetProperty(name, Any | BindingFlags.DeclaredOnly);
                if (pi != null) return pi.GetValue(target);
            }
            throw new MissingMemberException(target.GetType().FullName, name);
        }

        private static object GetField(object target, string name) => FindField(target, name).GetValue(target);

        private static void SetField(object target, string name, object value) => FindField(target, name).SetValue(target, value);

        private static FieldInfo FindField(object target, string name)
        {
            for (Type t = target.GetType(); t != null; t = t.BaseType)
            {
                var fi = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (fi != null) return fi;
            }
            throw new MissingFieldException(target.GetType().FullName, name);
        }

        private static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private static string Unwrap(Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            return ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace;
        }
    }
}
