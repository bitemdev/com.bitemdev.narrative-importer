using UnityEngine;
using System.Collections.Generic;

public class NarrativeConfig : ScriptableObject
{
    public string SpreadsheetID;
    public List<SheetMapping> Mappings = new List<SheetMapping>();

    [System.Serializable]
    public class SheetMapping
    {
        public string SheetName; // The tab name
        public string GID;       // The GID from the URL
        public string TargetFolder = "Assets/GameData/Narrative";
        public string ClassName; // e.g., "DialogueData"
    }
}