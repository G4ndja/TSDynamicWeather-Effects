using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildWeatherShader
{
    public static void Build()
    {
        const string path = "Assets/WeatherSurface.shader";
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
        if (shader == null || ShaderUtil.ShaderHasError(shader))
            throw new InvalidOperationException("Weather shader could not be compiled.");

        var asset = new AssetBundleBuild
        {
            assetBundleName = "tsweather.bundle",
            assetNames = new[] { path }
        };
        string output = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Build");
        Directory.CreateDirectory(output);
        if (BuildPipeline.BuildAssetBundles(output, new[] { asset }, BuildAssetBundleOptions.ChunkBasedCompression,
                BuildTarget.StandaloneWindows64) == null)
            throw new InvalidOperationException("Weather shader bundle was not built.");
    }
}
