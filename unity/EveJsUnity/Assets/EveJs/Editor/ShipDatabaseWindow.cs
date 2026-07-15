using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveJs.Movement.Unity;
using UnityEditor;
using UnityEngine;

namespace EveJs.Movement.Editor
{
    /// <summary>
    /// Tools/EVE/Ship Database — one-stop editor for configuring ships:
    /// browse/search all hulls in a ShipDatabase, edit them inline with the
    /// derived-stats inspector, and create/clone/delete definitions. New assets are
    /// stored next to the database asset.
    /// </summary>
    public class ShipDatabaseWindow : EditorWindow
    {
        private ShipDatabase _database;
        private Vector2 _listScroll;
        private Vector2 _inspectorScroll;
        private string _search = string.Empty;
        private ShipDefinition _selected;
        private UnityEditor.Editor _selectedEditor;

        [MenuItem("Tools/EVE/Ship Database")]
        public static void Open()
        {
            var window = GetWindow<ShipDatabaseWindow>("Ship Database");
            window.minSize = new Vector2(720, 400);
            window.AutoSelectDatabase();
        }

        private void OnEnable()
        {
            AutoSelectDatabase();
        }

        private void OnDisable()
        {
            DestroySelectedEditor();
        }

        private void AutoSelectDatabase()
        {
            if (_database != null)
            {
                return;
            }
            string guid = AssetDatabase.FindAssets("t:ShipDatabase").FirstOrDefault();
            if (!string.IsNullOrEmpty(guid))
            {
                _database = AssetDatabase.LoadAssetAtPath<ShipDatabase>(AssetDatabase.GUIDToAssetPath(guid));
            }
        }

        private void OnGUI()
        {
            DrawToolbar();

            if (_database == null)
            {
                EditorGUILayout.Space(20);
                EditorGUILayout.HelpBox(
                    "Assign or create a ShipDatabase asset. You can also generate EVE-flavored sample content via Tools/EVE/Create Sample Content.",
                    MessageType.Info);
                if (GUILayout.Button("Create New Ship Database", GUILayout.Height(28)))
                {
                    CreateDatabaseAsset();
                }
                return;
            }

            EditorGUILayout.BeginHorizontal();
            DrawShipList();
            DrawInspector();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            _database = (ShipDatabase)EditorGUILayout.ObjectField(
                _database, typeof(ShipDatabase), false, GUILayout.Width(220));
            _search = GUILayout.TextField(_search, EditorStyles.toolbarSearchField);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(_database == null))
            {
                if (GUILayout.Button("New Ship", EditorStyles.toolbarButton, GUILayout.Width(70)))
                {
                    CreateShip();
                }
                if (GUILayout.Button("Clone", EditorStyles.toolbarButton, GUILayout.Width(50)))
                {
                    CloneSelected();
                }
                if (GUILayout.Button("Delete", EditorStyles.toolbarButton, GUILayout.Width(50)))
                {
                    DeleteSelected();
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawShipList()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(280));
            _listScroll = EditorGUILayout.BeginScrollView(_listScroll);

            IEnumerable<ShipDefinition> ships = _database.ships.Where(s => s != null);
            if (!string.IsNullOrWhiteSpace(_search))
            {
                string needle = _search.Trim();
                ships = ships.Where(s =>
                    s.displayName.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0
                    || s.shipClass.ToString().IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0
                    || s.typeId.ToString().Contains(needle));
            }

            foreach (ShipDefinition ship in ships.OrderBy(s => s.shipClass).ThenBy(s => s.displayName))
            {
                bool isSelected = ship == _selected;
                EditorGUILayout.BeginHorizontal(isSelected ? "SelectionRect" : "box");
                EditorGUILayout.BeginVertical();
                EditorGUILayout.LabelField(ship.displayName, EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    $"{ship.shipClass}  ·  {ship.maxVelocityMs:0} m/s  ·  align {ship.AlignTimeSeconds:0.0}s  ·  warp {ship.warpSpeedAu:0.#} AU/s",
                    EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();
                EditorGUILayout.EndHorizontal();
                Rect rowRect = GUILayoutUtility.GetLastRect();
                if (Event.current.type == EventType.MouseDown && rowRect.Contains(Event.current.mousePosition))
                {
                    Select(ship);
                    Event.current.Use();
                }
            }

            // Duplicate typeId validation
            var duplicateIds = _database.ships
                .Where(s => s != null)
                .GroupBy(s => s.typeId)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            if (duplicateIds.Count > 0)
            {
                EditorGUILayout.HelpBox(
                    $"Duplicate typeIds: {string.Join(", ", duplicateIds)}",
                    MessageType.Warning);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawInspector()
        {
            EditorGUILayout.BeginVertical();
            _inspectorScroll = EditorGUILayout.BeginScrollView(_inspectorScroll);
            if (_selected == null)
            {
                EditorGUILayout.Space(20);
                EditorGUILayout.LabelField("Select a ship on the left, or create a new one.", EditorStyles.centeredGreyMiniLabel);
            }
            else
            {
                if (_selectedEditor == null || _selectedEditor.target != _selected)
                {
                    DestroySelectedEditor();
                    _selectedEditor = UnityEditor.Editor.CreateEditor(_selected);
                }
                _selectedEditor.OnInspectorGUI();
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void Select(ShipDefinition ship)
        {
            _selected = ship;
            EditorGUIUtility.PingObject(ship);
            Repaint();
        }

        private void DestroySelectedEditor()
        {
            if (_selectedEditor != null)
            {
                DestroyImmediate(_selectedEditor);
                _selectedEditor = null;
            }
        }

        private string DatabaseFolder()
        {
            string path = AssetDatabase.GetAssetPath(_database);
            return string.IsNullOrEmpty(path) ? "Assets" : Path.GetDirectoryName(path);
        }

        private void CreateDatabaseAsset()
        {
            string path = EditorUtility.SaveFilePanelInProject(
                "Create Ship Database", "ShipDatabase", "asset", "Choose where to store the ship database");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            var database = CreateInstance<ShipDatabase>();
            AssetDatabase.CreateAsset(database, path);
            AssetDatabase.SaveAssets();
            _database = database;
        }

        private void CreateShip()
        {
            var ship = CreateInstance<ShipDefinition>();
            ship.displayName = "New Ship";
            ship.typeId = _database.ships.Where(s => s != null).Select(s => s.typeId).DefaultIfEmpty(1000).Max() + 1;
            string folder = DatabaseFolder();
            string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/NewShip.asset");
            AssetDatabase.CreateAsset(ship, assetPath);
            Undo.RecordObject(_database, "Add Ship");
            _database.ships.Add(ship);
            EditorUtility.SetDirty(_database);
            AssetDatabase.SaveAssets();
            Select(ship);
        }

        private void CloneSelected()
        {
            if (_selected == null)
            {
                return;
            }
            ShipDefinition clone = Instantiate(_selected);
            clone.displayName = _selected.displayName + " Copy";
            clone.typeId = _database.ships.Where(s => s != null).Select(s => s.typeId).DefaultIfEmpty(1000).Max() + 1;
            string folder = DatabaseFolder();
            string assetPath = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{clone.displayName}.asset");
            AssetDatabase.CreateAsset(clone, assetPath);
            Undo.RecordObject(_database, "Clone Ship");
            _database.ships.Add(clone);
            EditorUtility.SetDirty(_database);
            AssetDatabase.SaveAssets();
            Select(clone);
        }

        private void DeleteSelected()
        {
            if (_selected == null)
            {
                return;
            }
            if (!EditorUtility.DisplayDialog(
                "Delete Ship",
                $"Delete \"{_selected.displayName}\" and its asset file?",
                "Delete",
                "Cancel"))
            {
                return;
            }
            Undo.RecordObject(_database, "Delete Ship");
            _database.ships.Remove(_selected);
            EditorUtility.SetDirty(_database);
            string path = AssetDatabase.GetAssetPath(_selected);
            DestroySelectedEditor();
            _selected = null;
            if (!string.IsNullOrEmpty(path))
            {
                AssetDatabase.DeleteAsset(path);
            }
            AssetDatabase.SaveAssets();
        }
    }
}
