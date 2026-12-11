using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;
using UnityEngine.EventSystems;

/// <summary>
/// Muestra una vista previa (en World Space) de una carta sobre la mesa.
/// Está pensado para usarse desde cualquier UI de tablero (PlayerBoardDisplay, etc.).
/// 
/// Uso típico:
/// - CardPreviewManager.Instance.Show(cardData|cardSO|sprite, followTransform, optionalWorldOffset)
/// - CardPreviewManager.Instance.Hide()
/// 
/// La vista previa se instancia bajo el Canvas ancestro del followTransform para asegurar orden y escala correctos.
/// </summary>
public class CardPreviewManager : MonoBehaviour
{
    public static CardPreviewManager Instance { get; private set; }

    [Header("Apariencia")]
    [Tooltip("Tamaño (en unidades de Canvas) de la carta de preview")] 
    public Vector2 previewSize = new Vector2(280f, 390f);
    [Tooltip("Offset en unidades de mundo respecto al objetivo (si no se especifica otro al mostrar)")]
    // Default offset: prefer preview shown to the LEFT of the card
    public Vector3 defaultWorldOffset = new Vector3(-0.18f, 0.12f, 0f);
    [Tooltip("Escala inicial de aparición (1 = tamaño final)")]
    public float popStartScale = 0.9f;
    [Tooltip("Duración de tween de aparición/desaparición")]
    public float tweenDuration = 0.15f;

    private RectTransform _previewRect;
    private Image _previewImage;
    private Canvas _currentCanvas;
    private bool _isHiding;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        // Persistente opcional (descomentar si se desea entre escenas)
        // DontDestroyOnLoad(gameObject);
    }

    public void Show(CardData data, Transform followTarget, Vector3? worldOffset = null)
    {
        if (data == null) return;
        // Forzar SIEMPRE la preview grande en pantalla si está disponible
        if (CardPreviewUI.Instance != null)
        {
            CardPreviewUI.Instance.ShowCardData(data);
            return;
        }
        // Si no existe CardPreviewUI, no mostrar preview pequeña (requerimiento)
    }

    public void Show(CardDataSO so, Transform followTarget, Vector3? worldOffset = null)
    {
        if (so == null) return;
        if (CardPreviewUI.Instance != null)
        {
            var cd = so.ToCardData();
            CardPreviewUI.Instance.ShowCardData(cd);
            return;
        }
        // Si no existe CardPreviewUI, no mostrar preview pequeña (requerimiento)
    }

    public void Show(Sprite sprite, Transform followTarget, Vector3? worldOffset = null)
    {
        if (sprite == null || followTarget == null) return;
        if (CardPreviewUI.Instance != null)
        {
            var temp = new CardData(-1, "Preview", CardType.Loot, "") { frontSprite = sprite, isFaceUp = true };
            CardPreviewUI.Instance.ShowCardData(temp);
            return;
        }
        // Si no existe CardPreviewUI, no mostrar preview pequeña (requerimiento)
    }

    public void Hide()
    {
        // Al desactivar la preview pequeña, no hay nada que ocultar aquí
    }

    /// <summary>
    /// Oculta inmediatamente sin tween (útil al entrar en modo targeting o al hacer click en vacío).
    /// </summary>
    public void HideImmediate()
    {
        // No-op: preview pequeña deshabilitada
    }

    private void OnDisable()
    {
        // Asegurar limpieza de tweens y objeto temporal
        if (_previewRect != null) _previewRect.DOKill();
        if (_previewImage != null) _previewImage.DOKill();
    }

    private void OnDestroy()
    {
        if (_previewRect != null) _previewRect.DOKill();
        if (_previewImage != null) _previewImage.DOKill();
        if (_previewRect != null)
        {
            Destroy(_previewRect.gameObject);
        }
        _previewRect = null;
        _previewImage = null;
        _currentCanvas = null;
    }

    private void EnsurePreview(Transform parent)
    {
        // Si cambia el canvas, destruimos la previa anterior para re-crear bajo el nuevo
        if (_currentCanvas != null && parent != null && _currentCanvas.transform != parent)
        {
            if (_previewRect != null)
            {
                Destroy(_previewRect.gameObject);
            }
            _previewRect = null;
            _previewImage = null;
            _currentCanvas = null;
        }

        if (_previewRect != null) return;

        var go = new GameObject("CardPreview", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _previewRect = go.GetComponent<RectTransform>();
        _previewImage = go.GetComponent<Image>();
        _previewRect.SetParent(parent, worldPositionStays: false);
        _previewRect.anchorMin = new Vector2(0.5f, 0.5f);
        _previewRect.anchorMax = new Vector2(0.5f, 0.5f);
        _previewRect.pivot = new Vector2(0.5f, 0.5f);
        _previewRect.localScale = Vector3.one;
        _previewRect.anchoredPosition3D = Vector3.zero;

        _currentCanvas = parent.GetComponentInParent<Canvas>();
    }

    private void Update()
    {
        // Si hay una preview visible y el usuario hace click en un área sin UI, ocultar inmediatamente.
        // Sin lógica: preview world-space deshabilitada
    }
}
