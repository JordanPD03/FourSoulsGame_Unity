using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

/// <summary>
/// Deja puesto el icono del programa (Assets/Art/Icon/app_icon.png), el nombre del producto y la versión 1.6 en Player Settings.
/// El título de la ventana lo pone WindowTitle en tiempo de ejecución.
/// </summary>
[InitializeOnLoad]
public static class AppIdentitySetup
{
    private const string IconPath = "Assets/Art/Icon/app_icon.png";
    public const string ProductName = "The Binding of Isaac - Four Souls v1.0"; // NO cambiar: la carpeta de partidas guardadas depende de este nombre

    static AppIdentitySetup() { EditorApplication.delayCall += Apply; }

    [MenuItem("Four Souls/Aplicar icono y versión del programa")]
    public static void Apply()
    {
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
        if (tex == null) return; // todavía importándose: se reintenta en la próxima recarga
        bool changed = false;
        var icons = PlayerSettings.GetIcons(NamedBuildTarget.Unknown, IconKind.Any);
        if (icons == null || icons.Length == 0 || icons[0] != tex)
        {
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { tex }, IconKind.Any);
            changed = true;
        }
        if (PlayerSettings.bundleVersion != "1.6") { PlayerSettings.bundleVersion = "1.6"; changed = true; }
        // Nombre del producto (sin ":", que no vale en carpetas de Windows; la ventana muestra el título con ":")
        if (PlayerSettings.productName != ProductName) { PlayerSettings.productName = ProductName; changed = true; }
        if (changed)
        {
            AssetDatabase.SaveAssets();
            Debug.Log("[AppIdentitySetup] Icono, nombre y versión 1.6 aplicados en Player Settings");
        }
    }
}
