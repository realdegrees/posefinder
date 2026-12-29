#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Posefinder.Editor
{
    /// <summary>Exports the clips of a local copy of Epic's Game Animation Sample: locates the required version of Unreal Engine, runs the export script in it without a
    /// window and imports the resulting FBX files.</summary>
    public sealed class SampleClips
    {
        [Serializable]
        sealed class ProjectFile
        {
            public string EngineAssociation = "";
        }

        [Serializable]
        sealed class Progress
        {
            public string state = "";
            public int wanted, done;
            public string[] failed = Array.Empty<string>();
        }

        public const string Page = "https://www.fab.com/listings/880e319a-a59e-4ed2-b268-b32dac7fa016";
        const string Clips = "Content/Characters/UEFN_Mannequin/Animations";

        /// <summary>Path of the .uproject file, the required engine version and its installation folder. Empty if not found.</summary>
        public string Project = "", Version = "", Engine = "";
        /// <summary>Error message for the user. Empty if the export can be started.</summary>
        public string Problem = "";

        Process? _unreal;
        string _to = "", _progress = "";
        DateTime _looked;
        Progress _state = new Progress();

        public bool Running => _unreal != null;
        public int Wanted => _state.wanted;
        public int Done => _state.done;
        public static string Staging => Path.GetFullPath("Library/Posefinder/Sample Clips");
        public static string Log => Staging + ".log";

        /// <param name="folder">The project folder of the sample or one of its parent folders.</param>
        /// <param name="engine">Installation folder selected by the user. If empty, it is looked up.</param>
        public static SampleClips Look(string folder, string engine)
        {
            var found = new SampleClips();
            if (folder.Length == 0)
            {
                found.Problem = "Select the project folder of the Game Animation Sample.";
                return found;
            }
            found.Project = Find(folder);
            if (found.Project.Length == 0)
            {
                found.Problem = "The folder does not contain the Game Animation Sample. Select the folder with GameAnimationSample.uproject.";
                return found;
            }
            found.Version = JsonUtility.FromJson<ProjectFile>(File.ReadAllText(found.Project)).EngineAssociation;
            string? own = engine.Length > 0 ? engine : Installed(found.Version);
            if (own == null)
            {
                found.Problem = $"The sample requires Unreal Engine {found.Version}, which was not found. Install it with the Epic Games Launcher, or select its folder under Advanced.";
                return found;
            }
            if (!File.Exists(Editor(own)))
            {
                found.Problem = $"{own} does not contain Unreal Engine. Select the installation folder, for example UE_{found.Version}.";
                return found;
            }
            string has = VersionOf(own);
            if (has.Length > 0 && has != found.Version)
            {
                found.Problem = $"The sample requires Unreal Engine {found.Version}, but {own} contains version {has}. Install {found.Version}, or download the sample for {has}.";
                return found;
            }
            found.Engine = own;
            return found;
        }

        static string Find(string folder)
        {
            if (!Directory.Exists(folder)) return "";
            var places = new List<string> { folder };
            places.AddRange(Directory.GetDirectories(folder));
            foreach (string place in places)
                foreach (string project in Directory.GetFiles(place, "*.uproject"))
                    if (Directory.Exists(Path.Combine(place, Clips))) return project;
            return "";
        }

        static string Editor(string engine) => Path.Combine(engine, Application.platform == RuntimePlatform.WindowsEditor
            ? "Engine/Binaries/Win64/UnrealEditor-Cmd.exe" : "Engine/Binaries/Mac/UnrealEditor-Cmd");

        [Serializable]
        sealed class BuildVersion
        {
            public int MajorVersion, MinorVersion;
        }

        static string VersionOf(string engine)
        {
            string file = Path.Combine(engine, "Engine/Build/Build.version");
            if (!File.Exists(file)) return "";
            var version = JsonUtility.FromJson<BuildVersion>(File.ReadAllText(file));
            return $"{version.MajorVersion}.{version.MinorVersion}";
        }

        /// <summary>Installation folder of a version as registered by the launcher or by a source build.</summary>
        static string? Installed(string version)
        {
            var places = new List<string>();
            if (Application.platform == RuntimePlatform.WindowsEditor)
            {
                places.Add(Registry($@"HKLM\SOFTWARE\EpicGames\Unreal Engine\{version}", "InstalledDirectory"));
                places.Add(Registry(@"HKCU\Software\Epic Games\Unreal Engine\Builds", version));
                places.Add($@"C:\Program Files\Epic Games\UE_{version}");
            }
            else places.Add($"/Users/Shared/Epic Games/UE_{version}");
            foreach (string place in places)
                if (place.Length > 0 && File.Exists(Editor(place))) return place;
            return null;
        }

        static string Registry(string key, string name)
        {
            using Process ask = Process.Start(new ProcessStartInfo("reg", $"query \"{key}\" /v \"{name}\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            string said = ask.StandardOutput.ReadToEnd();
            ask.WaitForExit();
            int at = said.IndexOf("REG_SZ", StringComparison.Ordinal);
            return at < 0 ? "" : said.Substring(at + 6).Trim();
        }

        /// <param name="to">Target folder in the project, for example Assets/Captured.</param>
        /// <param name="styles">Comma-separated movement styles, for example Neutral. Empty exports all.</param>
        /// <param name="groups">Comma-separated categories, for example Walk or Run. Empty exports all.</param>
        public void Start(string to, string styles, string groups, int limit = 0)
        {
            if (Problem.Length > 0) throw new InvalidOperationException(Problem);
            _to = to;
            _progress = Staging + "/progress.json";
            Directory.CreateDirectory(Staging);
            if (File.Exists(_progress)) File.Delete(_progress);
            string package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SampleClips).Assembly).resolvedPath;
            string script = $"{package}/Tools~/Game Animation Sample/extract.py".Replace('\\', '/');
            var start = new ProcessStartInfo(Editor(Engine))
            {
                Arguments = $"\"{Project}\" -run=pythonscript \"-script={script}\" -EnablePlugins=PythonScriptPlugin -unattended -nosplash -nosound -nop4 \"-abslog={Log}\"",
                UseShellExecute = false, CreateNoWindow = true,
            };
            start.Environment["POSEFINDER_OUT"] = Staging;
            start.Environment["POSEFINDER_HAVE"] = Path.GetFullPath(to);
            start.Environment["POSEFINDER_STYLES"] = styles;
            start.Environment["POSEFINDER_GROUPS"] = groups;
            start.Environment["POSEFINDER_LIMIT"] = limit.ToString();
            _unreal = Process.Start(start);
            try
            {
                _unreal!.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (InvalidOperationException)
            {
                // The process has exited already. The next Tick reports it.
            }
        }

        public void Stop()
        {
            if (_unreal is { HasExited: false }) _unreal.Kill();
            _unreal = null;
        }

        /// <summary>Updates the progress and imports finished clips. Call regularly while the export runs.</summary>
        /// <returns>The result message when the export has ended, otherwise null.</returns>
        public string? Tick()
        {
            if (_unreal == null) return null;
            bool ended = _unreal.HasExited;
            if (!ended && (DateTime.Now - _looked).TotalSeconds < 1) return null;
            _looked = DateTime.Now;
            if (File.Exists(_progress)) _state = JsonUtility.FromJson<Progress>(File.ReadAllText(_progress)) ?? _state;
            if (!ended) return null;
            _unreal.Dispose();
            _unreal = null;
            int moved = MoveIn();
            if (_state.state != "finished")
                return $"Unreal Engine exited before the export was complete. {moved} clips were imported. Start the export again to continue. See {Log} for details.";
            string failed = _state.failed.Length == 0 ? "" : $" {_state.failed.Length} clips could not be exported: {string.Join(", ", _state.failed)}.";
            return $"Imported {moved} clips into {_to}.{failed}";
        }

        const string Marker = "the file's own guid";

        /// <summary>Imports the first clip with animation only. Its import settings are copied to the other clips before Unity detects them, so that each clip is imported
        /// only once.</summary>
        static string Settings(string path)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.animationCompression = ModelImporterAnimationCompression.Off;
            importer.importBlendShapes = importer.importCameras = importer.importLights = importer.importVisibility = false;
            importer.SaveAndReimport();
            return File.ReadAllText(path + ".meta").Replace(AssetDatabase.AssetPathToGUID(path), Marker);
        }

        /// <summary>Clips are written outside the Assets folder, so that Unity does not import incomplete files.</summary>
        int MoveIn()
        {
            int moved = 0;
            string settings = "";
            foreach (string clip in Directory.GetFiles(Staging, "*.fbx", SearchOption.AllDirectories))
            {
                string notes = ClipAnnotations.PathBeside(clip);
                if (Path.GetFileName(clip).StartsWith("~") || !File.Exists(notes)) continue;
                string target = _to + clip.Substring(Staging.Length).Replace('\\', '/');
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (settings.Length > 0) File.WriteAllText(target + ".meta", settings.Replace(Marker, Guid.NewGuid().ToString("N")));
                foreach ((string from, string at) in new[] { (notes, ClipAnnotations.PathBeside(target)), (clip, target) })
                {
                    if (File.Exists(at)) File.Delete(at);
                    File.Move(from, at);
                }
                if (settings.Length == 0) settings = Settings(target);
                moved++;
            }
            AssetDatabase.Refresh();
            return moved;
        }
    }
}
