using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace NarrativeImporter.Editor
{
    public static class NarrativeParser
    {
        public static void SyncAll(NarrativeConfig config)
        {
            if (string.IsNullOrEmpty(config.SpreadsheetID))
            {
                Debug.LogError("[Narrative] Spreadsheet ID is missing in Config!");
                return;
            }

            foreach (var mapping in config.Mappings)
            {
                string url = $"https://docs.google.com/spreadsheets/d/{config.SpreadsheetID}/export?format=csv&gid={mapping.GID}";
                DownloadCSV(url, (csvText) => 
                {
                    ProcessSheet(mapping, csvText);
                });
            }
        }

        private static void ProcessSheet(NarrativeConfig.SheetMapping mapping, string csvText)
        {
            if (!Directory.Exists(mapping.TargetFolder)) 
                Directory.CreateDirectory(mapping.TargetFolder);

            var rows = ParseCSV(csvText);
            if (rows.Count < 2) return; // Need at least headers and one data row

            var headers = rows[0];
            
            Type targetType = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                targetType = assembly.GetType(mapping.ClassName);
                if (targetType != null) break;
            }

            if (targetType == null)
            {
                Debug.LogError($"[Narrative] Class '{mapping.ClassName}' not found. Check spelling or Assembly Definitions.");
                return;
            }

            // Start from 1 to skip headers
            for (int i = 1; i < rows.Count; i++)
            {
                string[] values = rows[i];
                if (values.Length == 0 || string.IsNullOrEmpty(values[0])) continue;

                UpdateOrCreateAsset(targetType, mapping.TargetFolder, headers, values);
            }
            
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Narrative] Successfully synced: {mapping.SheetName}");
        }

        private static void UpdateOrCreateAsset(Type type, string folderPath, string[] headers, string[] values)
        {
            string assetName = values[0]; // First column is always the ID/Name
            foreach (char c in Path.GetInvalidFileNameChars()) assetName = assetName.Replace(c, '_');

            string fullPath = $"{folderPath}/{assetName}.asset";
            ScriptableObject asset = AssetDatabase.LoadAssetAtPath(fullPath, type) as ScriptableObject;
            
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance(type);
                AssetDatabase.CreateAsset(asset, fullPath);
            }

            // Map columns to fields
            for (int j = 1; j < headers.Length; j++)
            {
                if (j >= values.Length) break;

                string fieldName = headers[j].Trim();
                string val = values[j];

                FieldInfo field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null)
                {
                    try { SetFieldValue(asset, field, val); }
                    catch (Exception e) { Debug.LogWarning($"[Narrative] Error in '{assetName}' column '{fieldName}': {e.Message}"); }
                }
            }
            
            EditorUtility.SetDirty(asset);
        }

        private static void SetFieldValue(object target, FieldInfo field, string value)
        {
            Type t = field.FieldType;

            // Basic Types
            if (t == typeof(int)) field.SetValue(target, int.Parse(value));
            else if (t == typeof(float)) field.SetValue(target, float.Parse(value.Replace(',', '.')));
            else if (t == typeof(bool)) field.SetValue(target, value.ToLower() == "true" || value == "1");
            else if (t == typeof(string)) field.SetValue(target, value.Replace("\\n", "\n"));
            
            // Enum Support
            else if (t.IsEnum) field.SetValue(target, Enum.Parse(t, value, true));

            // ScriptableObject Linkage
            else if (typeof(ScriptableObject).IsAssignableFrom(t))
            {
                field.SetValue(target, FindAssetByName(value, t));
            }

            // Array/List Handling (using ';' as separator)
            else if (t.IsArray || (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)))
            {
                ProcessSequenceField(target, field, value, t);
            }
        }

        private static void ProcessSequenceField(object target, FieldInfo field, string value, Type t)
        {
            string[] elements = value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            Type elementType = t.IsArray ? t.GetElementType() : t.GetGenericArguments()[0];
            
            IList list = t.IsArray ? Array.CreateInstance(elementType, elements.Length) : (IList)Activator.CreateInstance(t);

            for (int i = 0; i < elements.Length; i++)
            {
                object convertedVal = ConvertElement(elements[i].Trim(), elementType);
                if (t.IsArray) list[i] = convertedVal;
                else list.Add(convertedVal);
            }
            field.SetValue(target, list);
        }

        private static object ConvertElement(string val, Type type)
        {
            if (type == typeof(int)) return int.Parse(val);
            if (type == typeof(string)) return val;
            if (typeof(ScriptableObject).IsAssignableFrom(type)) return FindAssetByName(val, type);
            return null;
        }

        private static Object FindAssetByName(string name, Type type)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string filter = $"t:{type.Name} {name}";
            string[] guids = AssetDatabase.FindAssets(filter);
            if (guids.Length > 0)
            {
                return AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(guids[0]), type);
            }
            return null;
        }

        private static void DownloadCSV(string url, Action<string> onComplete)
        {
            UnityWebRequest req = UnityWebRequest.Get(url);
            var operation = req.SendWebRequest();

            // Since this is an Editor script, we use the update loop to wait for the download
            EditorApplication.CallbackFunction checkProgress = null;
            checkProgress = () =>
            {
                if (operation.isDone)
                {
                    if (req.result == UnityWebRequest.Result.Success) onComplete?.Invoke(req.downloadHandler.text);
                    else Debug.LogError($"[Narrative] Download failed: {req.error}");
                    
                    EditorApplication.update -= checkProgress;
                    req.Dispose();
                }
            };
            EditorApplication.update += checkProgress;
        }

        /// <summary>
        /// This method is a robust CSV parser, which reads character by character to correctly handle quotation marks, commas, end lines, etc.
        /// </summary>
        /// <param name="text"></param>
        /// <returns></returns>
        private static List<string[]> ParseCSV(string text)
        {
            List<string[]> rows = new List<string[]>();
            List<string> currentRow = new List<string>();
            StringBuilder currentField = new StringBuilder();
            bool insideQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c == '"')
                {
                    if (insideQuotes && i + 1 < text.Length && text[i + 1] == '"') // If it finds quotation marks inside quotation marks, verify if it's an error
                    {
                        currentField.Append('"');
                        i++; // Next quotation mark
                    }
                    else // If not an error, toggle between enter/exit quotation marks
                    {
                        insideQuotes = !insideQuotes;
                    }
                }
                else if (c == ',' && !insideQuotes) // End of field
                {
                    currentRow.Add(currentField.ToString().Trim());
                    currentField.Clear();
                }
                else if (c == '\n' && !insideQuotes) // End row
                {
                    currentRow.Add(currentField.ToString().Trim());
                    rows.Add(currentRow.ToArray());
                    currentRow.Clear();
                    currentField.Clear();
                }
                else if (c == '\r')
                {
                    if (insideQuotes)
                    {
                        currentField.Append(c);
                    }
                }
                else
                {
                    currentField.Append(c);
                }
            }

            if (currentRow.Count > 0 || currentField.Length > 0)
            {
                currentRow.Add(currentField.ToString().Trim());
                rows.Add(currentRow.ToArray());
            }

            return rows;
        }
    }
}