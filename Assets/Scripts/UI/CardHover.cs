using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class CardHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Header("Animación de Hover Individual")]
    public float extraHoverLiftY = 30f;   // levantamiento adicional solo para esta carta
    public float hoverScale = 1.1f;       // cuánto aumenta el tamaño
    public float duration = 0.25f;        // velocidad de la animación
    public Ease easeType = Ease.OutQuad;  // tipo de interpolación

    private RectTransform rectTransform;
    private Vector3 originalScale;
    private Vector2 positionBeforeHover;  // Guardar posición justo antes del hover
    private bool isHoveringCard = false;  // Track del estado de hover
    private CardPositionTracker positionTracker;
    private bool isSelected = false;      // Track del estado de selección
    private Outline outline;              // Referencia al componente Outline
    private Color originalOutlineColor;   // Color original del outline
    private Vector2 originalOutlineDistance; // Distancia/grosor original del outline
    private int originalSiblingIndex;     // Orden de apilado original para restaurar
    
    [Header("Selección")]
    public Color selectedOutlineColor = Color.yellow; // Color del outline cuando está seleccionada
    public Vector2 selectedOutlineDistance = new Vector2(4f, -4f); // Grosor del outline cuando está seleccionada

    void Awake()
    {
        rectTransform = GetComponent<RectTransform>();
        originalScale = rectTransform.localScale;
        // Hover discreto: la carta solo asoma un poco y casi no crece (antes subía entera y tapaba a sus vecinas; para leerla está la vista previa)
        extraHoverLiftY = Mathf.Min(extraHoverLiftY, 25f);
        hoverScale = 1f; // sin agrandar: crecer la hacía tapar a sus vecinas
        positionTracker = GetComponent<CardPositionTracker>();
        outline = GetComponent<Outline>();
        
        // Si no existe, agregarlo
        if (positionTracker == null)
        {
            positionTracker = gameObject.AddComponent<CardPositionTracker>();
        }
        
        // Guardar valores originales del outline
        if (outline != null)
        {
            originalOutlineColor = outline.effectColor;
            originalOutlineDistance = outline.effectDistance;
        }
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (isHoveringCard) return; // Evitar entradas múltiples
        isHoveringCard = true;
        
        // Guardar índice de apilado para restaurarlo al salir
        originalSiblingIndex = rectTransform.GetSiblingIndex();
        
        // Usar la posición con hover base del tracker (calculada, no la actual que puede estar en animación)
        if (positionTracker != null && positionTracker.baseHoverPosition != Vector2.zero)
        {
            positionBeforeHover = positionTracker.baseHoverPosition;
        }
        else
        {
            // Fallback: usar posición actual
            positionBeforeHover = rectTransform.anchoredPosition;
        }
        
        // Cancelar cualquier animación anterior
        rectTransform.DOKill();

        // Levantar EXTRA desde la posición con hover base
        float targetY = positionBeforeHover.y + extraHoverLiftY;
        rectTransform.DOAnchorPosY(targetY, duration).SetEase(easeType);
        rectTransform.DOScale(originalScale * hoverScale, duration).SetEase(easeType);
        
        // Sin traer al frente: el abanico mantiene siempre su orden (cada carta encima de la de su izquierda); la carta solo se levanta
    }

    // Vigilante: si el puntero ya no está sobre la carta pero sigue "en hover" (se perdió el OnPointerExit porque la mano se
    // reorganizó o un panel la tapó), la carta quedaba agrandada encima de sus vecinas y tapaba la del medio.
    private float _offSince = -1f;
    private Camera _uiCam; private bool _camResolved;
    void Update()
    {
        if (!isHoveringCard || isSelected) { _offSince = -1f; return; }
        if (!_camResolved)
        {
            var cv = GetComponentInParent<Canvas>();
            _uiCam = cv != null && cv.renderMode != RenderMode.ScreenSpaceOverlay ? cv.worldCamera : null;
            _camResolved = true;
        }
        bool over = RectTransformUtility.RectangleContainsScreenPoint(rectTransform, Input.mousePosition, _uiCam);
        if (over) { _offSince = -1f; return; }
        if (_offSince < 0f) { _offSince = Time.unscaledTime; return; }
        if (Time.unscaledTime - _offSince > 0.15f) { _offSince = -1f; OnPointerExit(null); }
    }

    /// <summary>La mano se reorganizó: la carta vuelve en el acto a su tamaño normal (sin hover individual).</summary>
    public void ForceUnhover()
    {
        if (!isHoveringCard || isSelected) return;
        isHoveringCard = false;
        rectTransform.DOKill();
        rectTransform.localScale = originalScale;
    }

    // Método público para forzar hover (usado por PlayerHandUI)
    public void ForceHover()
    {
        // Si ya está en hover, primero resetear el flag
        if (isHoveringCard)
        {
            isHoveringCard = false;
        }

        // Solo aplicar el hover individual si la mano del jugador está en estado de hover
        PlayerHandUI playerHand = GetComponentInParent<PlayerHandUI>();
        if (playerHand != null && !playerHand.IsHovering)
        {
            return; // Evita que una invocación retrasada vuelva a levantar la carta fuera del área
        }

        // Crear un PointerEventData dummy y aplicar
        PointerEventData dummyData = new PointerEventData(EventSystem.current);
        OnPointerEnter(dummyData);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        // Restaurar orden de apilado al salir del hover
        rectTransform.SetSiblingIndex(originalSiblingIndex);

        // Si la carta está seleccionada, no bajar posición/escala, solo restaurar z-order
        if (isSelected) return;

        if (!isHoveringCard) return; // Solo salir si estábamos en hover
        isHoveringCard = false;
        
        // Regresar a la posición con hover base (no individual)
        rectTransform.DOKill();

        rectTransform.DOAnchorPos(positionBeforeHover, duration).SetEase(Ease.InQuad);
        rectTransform.DOScale(originalScale, duration).SetEase(Ease.InQuad);
    }

    // Método para resetear forzadamente (útil cuando PlayerHandUI reorganiza)
    public void ResetHover()
    {
        // Siempre limpiar el hover individual (aunque esté seleccionada)
        if (isHoveringCard)
        {
            isHoveringCard = false;
            rectTransform.DOKill();
            rectTransform.DOScale(originalScale, duration).SetEase(Ease.InQuad);
        }
    }

    // Marco de selección: 4 barras amarillas por FUERA de la carta (encima de todo, sin tapar la carta), pulsando
    private GameObject _selectFrame;
    private CanvasGroup _selectFrameGroup;
    private const float SelectFrameThickness = 12f;

    private void ShowSelectFrame(bool on)
    {
        if (!on)
        {
            if (_selectFrameGroup != null) DOTween.Kill(_selectFrameGroup);
            if (_selectFrame != null) _selectFrame.SetActive(false);
            return;
        }
        if (_selectFrame == null)
        {
            _selectFrame = new GameObject("SelectFrame", typeof(RectTransform), typeof(CanvasGroup), typeof(LayoutElement));
            _selectFrame.transform.SetParent(transform, false);
            _selectFrame.GetComponent<LayoutElement>().ignoreLayout = true;
            var frt = (RectTransform)_selectFrame.transform;
            frt.anchorMin = Vector2.zero; frt.anchorMax = Vector2.one; frt.offsetMin = Vector2.zero; frt.offsetMax = Vector2.zero;
            _selectFrameGroup = _selectFrame.GetComponent<CanvasGroup>();
            _selectFrameGroup.blocksRaycasts = false; _selectFrameGroup.interactable = false;
            float t = SelectFrameThickness;
            // (anchorMin, anchorMax, offsetMin, offsetMax): arriba, abajo, izquierda, derecha
            AddFrameBar(new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-t, 0f), new Vector2(t, t));
            AddFrameBar(new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(-t, -t), new Vector2(t, 0f));
            AddFrameBar(new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-t, 0f), new Vector2(0f, 0f));
            AddFrameBar(new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(t, 0f));
        }
        _selectFrame.transform.SetAsLastSibling();
        _selectFrame.SetActive(true);
        DOTween.Kill(_selectFrameGroup);
        _selectFrameGroup.alpha = 1f;
        _selectFrameGroup.DOFade(0.5f, 0.45f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetUpdate(true).SetTarget(_selectFrameGroup).SetLink(_selectFrame);
    }

    private void AddFrameBar(Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var go = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(_selectFrame.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = aMin; rt.anchorMax = aMax; rt.offsetMin = oMin; rt.offsetMax = oMax;
        var img = go.GetComponent<Image>();
        img.color = new Color(1f, 0.9f, 0.05f, 1f); // amarillo vivo
        img.raycastTarget = false;
    }

    /// <summary>
    /// Establece el estado de selección de la carta
    /// </summary>
    public void SetSelected(bool selected)
    {
        isSelected = selected;
        
        if (selected)
        {
            // Cambiar color y grosor del outline
            if (outline != null)
            {
                outline.effectColor = selectedOutlineColor;
                outline.effectDistance = selectedOutlineDistance;
            }
            ShowSelectFrame(true); // marco amarillo sólido y pulsante alrededor de la carta (como el verde de los monstruos)
            
            // Mantener el hover individual activo SOLO si la mano está en hover
            if (!isHoveringCard)
            {
                PlayerHandUI playerHand = GetComponentInParent<PlayerHandUI>();
                if (playerHand != null && playerHand.IsHovering)
                {
                    // Forzar hover si no está activo
                    PointerEventData dummyData = new PointerEventData(EventSystem.current);
                    OnPointerEnter(dummyData);
                }
            }
        }
        else
        {
            // Restaurar color y grosor original del outline
            if (outline != null)
            {
                outline.effectColor = originalOutlineColor;
                outline.effectDistance = originalOutlineDistance;
            }
            ShowSelectFrame(false);
            
            // Al deseleccionar, bajar la carta
            if (isHoveringCard)
            {
                isHoveringCard = false;
                rectTransform.DOKill();
                
                // Verificar si la mano está en estado de hover
                PlayerHandUI playerHand = GetComponentInParent<PlayerHandUI>();
                Vector2 targetPos;
                
                if (playerHand != null && positionTracker != null)
                {
                    // Si la mano NO está en hover, usar posición base
                    // Si la mano SÍ está en hover, usar posición con hover base
                    targetPos = positionTracker.baseHoverPosition;
                }
                else
                {
                    // Fallback
                    targetPos = positionBeforeHover;
                }
                
                rectTransform.DOAnchorPos(targetPos, duration).SetEase(Ease.InQuad);
                rectTransform.DOScale(originalScale, duration).SetEase(Ease.InQuad);
            }
        }
    }
}
