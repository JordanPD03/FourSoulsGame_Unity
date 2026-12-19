using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Botón "Listo" para los descartes libres (Goat Head: descarta cualquier número de cartas de Loot). Aparece sobre la mano solo
/// para quien está eligiendo; al pulsarlo termina la selección con las cartas ya marcadas.
/// </summary>
public class LootDiscardFinishButton : MonoBehaviour
{
    private static LootDiscardFinishButton s_instance;
    private Button _button;
    private TextMeshProUGUI _label;
    private int _lastCount = -1;

    /// <summary>Lo llama la mano cada frame: crea / muestra / oculta el botón según el estado de la selección.</summary>
    public static void Sync()
    {
        var gm = GameManager.Instance;
        bool show = gm != null && gm.IsOpenLootDiscard && gm.IsLocalLootSelector;
        if (!show)
        {
            if (s_instance != null && s_instance.gameObject.activeSelf) s_instance.gameObject.SetActive(false);
            return;
        }
        if (s_instance == null && !Build()) return;
        if (!s_instance.gameObject.activeSelf) { s_instance.gameObject.SetActive(true); s_instance._lastCount = -1; }
        int n = gm.LootDiscardPickedCount;
        if (n != s_instance._lastCount)
        {
            s_instance._lastCount = n;
            s_instance._label.text = n == 0 ? "No descartar" : $"Listo: descartar {n}";
        }
    }

    private static bool Build()
    {
        Canvas canvas = null;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.previewContainer != null)
            canvas = CardPreviewUI.Instance.previewContainer.GetComponentInParent<Canvas>(true);
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return false;
        canvas = canvas.rootCanvas;

        var go = new GameObject("LootDiscardFinishButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(canvas.transform, false);
        AboveHandCanvas.Apply(go, 90); // por encima de las cartas de la mano
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, 330f);
        rt.sizeDelta = new Vector2(360f, 70f);
        var img = go.GetComponent<Image>();
        img.color = new Color(0.85f, 0.25f, 0.25f, 1f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;

        var tgo = new GameObject("Label", typeof(RectTransform));
        tgo.transform.SetParent(go.transform, false);
        var trt = tgo.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(12f, 4f); trt.offsetMax = new Vector2(-12f, -4f);
        var t = tgo.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = 30f;
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;

        s_instance = go.AddComponent<LootDiscardFinishButton>();
        s_instance._button = btn;
        s_instance._label = t;
        btn.onClick.AddListener(OnClick);
        return true;
    }

    private static void OnClick()
    {
        var gm = GameManager.Instance;
        if (gm == null || !gm.IsOpenLootDiscard) return;
        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            NetworkGameBridge.Instance?.FinishLootDiscardSelectionServerRpc();
            gm.ClearLocalLootDiscardSelectionUIOnly();
        }
        else gm.FinishOpenLootDiscardSelection(null);
        if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.HidePreview();
        if (s_instance != null) s_instance.gameObject.SetActive(false);
    }
}
