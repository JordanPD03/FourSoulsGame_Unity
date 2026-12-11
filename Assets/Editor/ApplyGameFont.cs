#if UNITY_EDITOR
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

/// <summary>
/// Herramienta de una sola vez: crea el TMP Font Asset de boi y lo aplica a TODO el
/// juego (prefabs, escenas, campos TMP_FontAsset serializados y la fuente por defecto de TMP,
/// que es la que usan los textos creados por código). Menú: Four Souls > Aplicar fuente boi.
/// </summary>
public static class ApplyGameFont
{
    const string FontSourcePath = "Assets/Resources/Fonts/boi.otf";
    const string FontAssetPath = "Assets/Resources/Fonts/boi SDF.asset";

    [MenuItem("Four Souls/Aplicar fuente boi")]
    public static void Apply()
    {
        if (!EditorUtility.DisplayDialog("Aplicar fuente boi",
            "Esto modifica TODOS los prefabs y escenas del proyecto (textos TMP) y guarda los cambios. Se recomienda tener el proyecto en control de versiones. ¿Continuar?",
            "Aplicar", "Cancelar"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var fontAsset = GetOrCreateFontAsset();
        if (fontAsset == null) return;

        SetTmpDefault(fontAsset);
        s_outlineMat = GetOrCreateOutlineMaterial(fontAsset);
        int prefabs = ApplyToPrefabs(fontAsset);
        int scenes = ApplyToScenes(fontAsset);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[ApplyGameFont] Listo: fuente por defecto de TMP cambiada, {prefabs} prefabs y {scenes} escenas actualizados.");
    }

    const string OutlineMatPath = "Assets/Resources/Fonts/boi SDF Outline.mat";
    static Material s_outlineMat;

    /// <summary>Material compartido de la fuente con contorno negro (para los textos blancos).</summary>
    static Material GetOrCreateOutlineMaterial(TMP_FontAsset fa)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(OutlineMatPath);
        if (mat == null)
        {
            mat = new Material(fa.material);
            AssetDatabase.CreateAsset(mat, OutlineMatPath);
        }
        mat.shader = fa.material.shader;
        mat.mainTexture = fa.atlasTexture;
        mat.EnableKeyword(ShaderUtilities.Keyword_Outline);
        mat.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
        mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.14f);
        mat.SetFloat(ShaderUtilities.ID_Sharpness, 0.4f);
        mat.SetFloat(ShaderUtilities.ID_OutlineSoftness, 0f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static bool IsWhiteish(Color c) => c.r > 0.85f && c.g > 0.85f && c.b > 0.85f;

    /// <summary>Asigna la fuente; si el texto es blanco, además le pone el material con borde negro.</summary>
    static bool ApplyToText(TMP_Text t, TMP_FontAsset fa)
    {
        bool changed = false;
        if (t.font != fa) { t.font = fa; changed = true; }
        if (s_outlineMat != null && IsWhiteish(t.color) && t.fontSharedMaterial != s_outlineMat)
        {
            t.fontSharedMaterial = s_outlineMat;
            changed = true;
        }
        if (changed) EditorUtility.SetDirty(t);
        return changed;
    }

    static TMP_FontAsset GetOrCreateFontAsset()
    {
        var existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (existing != null) return existing;

        var font = AssetDatabase.LoadAssetAtPath<Font>(FontSourcePath);
        if (font == null)
        {
            Debug.LogError($"[ApplyGameFont] No se encontró la fuente en {FontSourcePath}");
            return null;
        }

        // Dinámico: agrega al atlas los caracteres que se necesiten (ñ, á, é, ¡, ¿...) sin listarlos.
        var fa = TMP_FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
        if (fa == null)
        {
            Debug.LogError("[ApplyGameFont] No se pudo crear el TMP Font Asset.");
            return null;
        }
        fa.name = "boi SDF";
        AssetDatabase.CreateAsset(fa, FontAssetPath);

        if (fa.material != null)
        {
            fa.material.name = fa.name + " Material";
            AssetDatabase.AddObjectToAsset(fa.material, fa);
        }
        if (fa.atlasTextures != null)
        {
            for (int i = 0; i < fa.atlasTextures.Length; i++)
            {
                var tex = fa.atlasTextures[i];
                if (tex == null) continue;
                tex.name = fa.name + " Atlas" + (i == 0 ? "" : " " + i);
                AssetDatabase.AddObjectToAsset(tex, fa);
            }
        }
        EditorUtility.SetDirty(fa);
        AssetDatabase.SaveAssets();
        return fa;
    }

    static void SetTmpDefault(TMP_FontAsset fa)
    {
        var settings = TMP_Settings.instance;
        if (settings == null) return;
        var so = new SerializedObject(settings);
        var prop = so.FindProperty("m_defaultFontAsset");
        if (prop == null) return;
        prop.objectReferenceValue = fa;
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(settings);
    }

    static bool IsProjectAsset(string path) =>
        !path.StartsWith("Assets/TextMesh Pro/") && !path.StartsWith("Packages/");

    static int ApplyToPrefabs(TMP_FontAsset fa)
    {
        int changed = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!IsProjectAsset(path)) continue;

            var root = PrefabUtility.LoadPrefabContents(path);
            bool dirty = false;
            foreach (var t in root.GetComponentsInChildren<TMP_Text>(true))
            {
                dirty |= ApplyToText(t, fa);
            }
            dirty |= ReplaceSerializedFontRefs(root.GetComponentsInChildren<MonoBehaviour>(true), fa);
            if (dirty) { PrefabUtility.SaveAsPrefabAsset(root, path); changed++; }
            PrefabUtility.UnloadPrefabContents(root);
        }
        return changed;
    }

    static int ApplyToScenes(TMP_FontAsset fa)
    {
        int changed = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!IsProjectAsset(path)) continue;

            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            bool dirty = false;
            foreach (var go in scene.GetRootGameObjects())
            {
                foreach (var t in go.GetComponentsInChildren<TMP_Text>(true))
                {
                    dirty |= ApplyToText(t, fa);
                }
                dirty |= ReplaceSerializedFontRefs(go.GetComponentsInChildren<MonoBehaviour>(true), fa);
            }
            if (dirty) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); changed++; }
        }
        return changed;
    }

    // Campos serializados tipo TMP_FontAsset en scripts propios (ej: TargetingManager.promptFont).
    static bool ReplaceSerializedFontRefs(IEnumerable<MonoBehaviour> behaviours, TMP_FontAsset fa)
    {
        bool dirty = false;
        foreach (var mb in behaviours)
        {
            if (mb == null || mb is TMP_Text) continue;
            var so = new SerializedObject(mb);
            var it = so.GetIterator();
            bool modified = false;
            for (bool enter = true; it.NextVisible(enter); enter = true)
            {
                if (it.propertyType == SerializedPropertyType.ObjectReference
                    && it.objectReferenceValue is TMP_FontAsset old && old != fa)
                {
                    it.objectReferenceValue = fa;
                    modified = true;
                }
            }
            if (modified) { so.ApplyModifiedProperties(); EditorUtility.SetDirty(mb); dirty = true; }
        }
        return dirty;
    }
}
#endif
