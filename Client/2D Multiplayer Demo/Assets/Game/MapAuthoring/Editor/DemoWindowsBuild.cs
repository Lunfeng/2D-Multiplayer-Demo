using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.MapAuthoring
{
    public static class DemoWindowsBuild
    {
        public static void Build()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int outputFlag = Array.IndexOf(arguments, "-demoBuildOut");
            if (outputFlag < 0 || outputFlag + 1 >= arguments.Length)
                throw new ArgumentException("Missing -demoBuildOut path.");

            string output = Path.GetFullPath(arguments[outputFlag + 1]);
            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            var backend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone);
            Debug.Log($"Building Unity {Application.unityVersion}, StandaloneWindows64, {backend}.");
            var result = BuildPipeline.BuildPlayer(scenes, output, BuildTarget.StandaloneWindows64, BuildOptions.None);
            if (result.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"Windows build failed: {result.summary.result}.");
            Debug.Log($"Windows build succeeded. Output={output} bytes={result.summary.totalSize}");
        }
    }
}
