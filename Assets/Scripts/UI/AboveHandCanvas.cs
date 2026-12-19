using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Mantiene un panel grande (decisiones, elecciones, ordenar mazo, descarte...) SIEMPRE por encima de la mano del jugador:
/// el canvas de la mano puede subir de orden en partida, y con un orden fijo las cartas terminaban tapando los botones.
/// </summary>
public class AboveHandCanvas : MonoBehaviour
{
    public int offset = 100;
    private Canvas _canvas;
    private const int MaxOrder = 31000; // la pantalla de victoria (32000) siempre queda encima

    public static void Apply(GameObject go, int offset = 100)
    {
        if (go == null) return;
        var a = go.GetComponent<AboveHandCanvas>();
        if (a == null) a = go.AddComponent<AboveHandCanvas>();
        a.offset = offset;
        a.Sync();
    }

    private void Awake() { EnsureCanvas(); }

    private void EnsureCanvas()
    {
        if (_canvas != null) return;
        _canvas = GetComponent<Canvas>();
        if (_canvas == null) _canvas = gameObject.AddComponent<Canvas>();
        if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();
    }

    private void LateUpdate() { Sync(); }

    public void Sync()
    {
        EnsureCanvas();
        if (_canvas == null || _canvas.renderMode == RenderMode.ScreenSpaceOverlay && _canvas.isRootCanvas) return; // overlay raíz: ya va encima de todo
        _canvas.overrideSorting = true;
        try { _canvas.sortingLayerName = "UI"; } catch { }
        int want = Mathf.Clamp(PlayerHandUI.HandSortingOrder + offset, 10100, MaxOrder);
        if (_canvas.sortingOrder != want) _canvas.sortingOrder = want;
    }
}
