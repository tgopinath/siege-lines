using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SiegeLines.EditorTools
{
    /// <summary>
    /// Browser build into Builds/Web (played inside games.baniantreee.com):
    /// Unity -batchmode -projectPath . -buildTarget WebGL -executeMethod SiegeLines.EditorTools.WebBuild.Run -logFile Builds/web.log
    /// </summary>
    public static class WebBuild
    {
        public static void Run()
        {
            bool ok = false;
            try
            {
            ProjectSetup.Apply();
            LevelBaker.Bake();
            PlayerSettings.WebGL.template = "PROJECT:Full";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = false; // vercel.json sends the encoding headers
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Low);
            PlayerSettings.runInBackground = false;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = "Builds/Web",
                target = BuildTarget.WebGL,
                targetGroup = BuildTargetGroup.WebGL
            });
            ok = report.summary.result == BuildResult.Succeeded;
            Debug.Log($"[Web] {report.summary.result}, {report.summary.totalErrors} errors, {report.summary.totalTime}");
            }
            catch (System.Exception e) { Debug.LogException(e); }
            EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
