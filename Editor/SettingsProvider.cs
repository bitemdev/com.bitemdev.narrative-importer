using UnityEditor;
using UnityEngine;
using NarrativeImporter.Editor;

static class NarrativeSettingsRegister
{
    [SettingsProvider]
    public static SettingsProvider CreateNarrativeSettingsProvider()
    {
        var provider = new SettingsProvider("Project/Narrative Importer", SettingsScope.Project)
        {
            guiHandler = (searchContext) =>
            {
                var settings = GetOrCreateConfig();
                
                Editor.CreateEditor(settings).OnInspectorGUI();
                
                GUILayout.Space(20);
                
                if (GUILayout.Button("Sync All Sheets", GUILayout.Height(30)))
                {
                    NarrativeParser.SyncAll(settings);
                }
            },
            keywords = new System.Collections.Generic.HashSet<string>(new[] { "Narrative", "Spreadsheet", "Google" })
        };
        return provider;
    }

    private static NarrativeConfig GetOrCreateConfig()
    {
        string path = "Assets/NarrativeConfig.asset";
        var config = AssetDatabase.LoadAssetAtPath<NarrativeConfig>(path);
        if (config == null)
        {
            config = ScriptableObject.CreateInstance<NarrativeConfig>();
            AssetDatabase.CreateAsset(config, path);
            AssetDatabase.SaveAssets();
        }
        return config;
    }
}