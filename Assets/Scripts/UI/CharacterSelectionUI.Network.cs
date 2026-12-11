using UnityEngine;

/// <summary>
/// Extensión (partial) de CharacterSelectionUI específica para el prototipo de red:
/// reutiliza el mismo panel/texto de estado (statusText) que ya usa la selección normal
/// para mostrar un mensaje de espera mientras los demás jugadores todavía están eligiendo
/// su personaje en sus propias pantallas. Separado en su propio archivo para no mezclar
/// código de red dentro del script principal de esta UI.
/// </summary>
public partial class CharacterSelectionUI
{
    /// <summary>
    /// Mantiene (o reactiva) el panel de selección visible, mostrando un mensaje de espera
    /// con el mismo TMP_Text/estilo (statusText) que ya usa esta pantalla para "Selecciona
    /// tu personaje" / "Personaje seleccionado: X".
    /// </summary>
    public void ShowWaitingForOthersMessage(string message = "Esperando a que los demás jugadores elijan su personaje...")
    {
        if (selectionPanel != null && !selectionPanel.activeSelf)
        {
            selectionPanel.SetActive(true);
        }
        if (statusText != null)
        {
            statusText.text = message;
        }
    }

    /// <summary>
    /// Oculta el panel de selección (usado una vez que el servidor confirma que todos
    /// los jugadores ya eligieron y el setup real está por empezar).
    /// </summary>
    public void HideSelectionPanel()
    {
        if (selectionPanel != null)
        {
            selectionPanel.SetActive(false);
        }
    }
}
