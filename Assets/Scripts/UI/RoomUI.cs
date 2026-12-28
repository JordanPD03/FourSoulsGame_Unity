using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Muestra la habitación activa boca arriba sobre el mazo de habitaciones (MazoSalas) y los botones de sus habilidades "$:".
/// Clic en la carta = vista previa grande. Los botones solo se habilitan para el jugador activo en su fase de acción.
/// Runtime (sin prefab); se adjunta al GameManager.
/// </summary>
public class RoomUI : MonoBehaviour
{
    public static RoomUI Instance { get; private set; }

    private Canvas _overlay;            // canvas propio por encima de todo (los botones y la preview no los tapa ninguna otra UI)
    private RectTransform _previewRoot;
    private Image _previewImage;
    private float _previewOpenedAt;
    private CardData _previewShownRoom;
    // Gus (habitación atacable): botón ATACAR debajo de la carta en la vista previa
    private Button _previewAttackBtn;
    private System.Action _onPreviewAttack;
    private RectTransform _previewBorder;
    private WorldTargetable _cardTarget;
    private float _autoHideAt = -1f; // aviso automático (habitación que entra en juego): se cierra sola aunque quien la abrió se haya desactivado
    public bool IsPreviewOpen => _previewRoot != null && _previewRoot.gameObject.activeSelf;
    private SpriteRenderer _deckRenderer;
    private GameObject _cardGO;
    private SpriteRenderer _cardSR;
    private RectTransform _buttonsRoot;
    private readonly List<Button> _buttons = new List<Button>();
    private CardData _shown;
    private bool _subscribed;

    private void Awake() { Instance = this; }

    private void Start() { TrySubscribe(); }


    private void Update()
    {
        if (!_subscribed) TrySubscribe();
        if (_previewRoot != null && _previewRoot.gameObject.activeSelf && ChatUI.EscPressed()) HidePreview();
        // Cierre trabado (la animación de salida se cortó y nunca terminó): se cierra igual
        if (_previewClosing && Time.unscaledTime - _closingSince > 1f) { _previewClosing = false; if (_previewRoot != null) _previewRoot.gameObject.SetActive(false); }
        if (_autoHideAt > 0f && (Time.unscaledTime >= _autoHideAt || CardPreviewUI.LocalPanelOpen)) { _autoHideAt = -1f; HidePreview(); } // un aviso no tapa un panel de decisión
        // Cualquier clic la cierra (aunque otra capa, como una selección de objetivo, tape el botón del fondo)
        if (_previewRoot != null && _previewRoot.gameObject.activeSelf && Time.unscaledTime - _previewOpenedAt > 0.15f
            && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) && !PointerOverPreviewAttack()) HidePreview();
        UpdateButtons();
        UpdateGoalBadge();
        if (_cardGO != null && _cardGO.activeSelf) SwapDeckTargetable();
        bool roomIsMonster = MonsterSlotManager.Instance != null && MonsterSlotManager.Instance.RoomSlot != null; // Gus: su carta de monstruo ocupa este lugar
        if (_cardSR != null) _cardSR.enabled = !roomIsMonster;
        if (_cardGO != null)
        {
            var col = _cardGO.GetComponent<BoxCollider2D>();
            if (col != null) col.enabled = !roomIsMonster && !(TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting);
        }
    }

    private void OnDestroy()
    {
        if (_subscribed && GameManager.Instance != null) { GameManager.Instance.OnRoomChanged -= HandleRoomChanged; GameManager.Instance.OnSocialGoalsChanged -= HandleSocialGoalsChanged; }
        if (_goalBadge != null) Destroy(_goalBadge.gameObject);
        if (Instance == this) Instance = null;
    }

    private void TrySubscribe()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        gm.OnRoomChanged += HandleRoomChanged;
        gm.OnSocialGoalsChanged += HandleSocialGoalsChanged;
        _subscribed = true;
        if (gm.CurrentRoom != null) HandleRoomChanged(null, gm.CurrentRoom, true);
    }

    private bool EnsureCard()
    {
        if (_cardGO != null) return true;
        var deck = GameObject.Find("MazoSalas");
        if (deck == null) { Debug.LogWarning("[RoomUI] No se encontró 'MazoSalas'."); return false; }
        _deckRenderer = deck.GetComponent<SpriteRenderer>();

        _cardGO = new GameObject("RoomCard");
        _cardGO.transform.position = deck.transform.position;
        _cardSR = _cardGO.AddComponent<SpriteRenderer>();
        if (_deckRenderer != null)
        {
            _cardSR.sortingLayerID = _deckRenderer.sortingLayerID;
            _cardSR.sortingOrder = _deckRenderer.sortingOrder + 1;
        }
        _cardGO.AddComponent<BoxCollider2D>();
        _cardGO.AddComponent<RoomCardClick>();
        // El pulso/brillo de "elige un mazo" (Sleight of Hand) debe verse en la carta visible, no en el mazo que queda debajo
        _cardTarget = _cardGO.AddComponent<WorldTargetable>();
        _cardTarget.targetType = TargetType.Deck;
        _cardTarget.deckType = DeckType.Room;
        _cardTarget.enableHoverEffect = false;
        _cardGO.SetActive(false);
        return true;
    }

    /// <summary>Con una habitación boca arriba, el objetivo "mazo de habitaciones" es la carta visible; el mazo de debajo deja de resaltarse.</summary>
    private void SwapDeckTargetable()
    {
        if (_deckRenderer == null) return;
        var deckWT = _deckRenderer.GetComponent<WorldTargetable>();
        if (deckWT != null && deckWT != _cardTarget && deckWT.enabled) deckWT.enabled = false;
    }

    private void HandleRoomChanged(CardData oldRoom, CardData newRoom, bool isInitial)
    {
        _shown = newRoom;
        if (!EnsureCard()) return;
        if (newRoom == null)
        {
            _cardGO.transform.DOKill();
            _cardGO.SetActive(false);
            RebuildButtons(null);
            return;
        }

        Sprite sp = newRoom.frontSprite;
        if (sp == null && !string.IsNullOrEmpty(newRoom.frontSpritePath)) sp = Resources.Load<Sprite>(newRoom.frontSpritePath);
        _cardSR.sprite = sp;
        // Un poco por delante del mazo (hacia la cámara): a la misma profundidad, el clic a veces lo tomaba el colisionador del
        // mazo de abajo y la vista previa de la habitación no se abría
        if (_deckRenderer != null) { var c = _deckRenderer.bounds.center; _cardGO.transform.position = new Vector3(c.x, c.y, _deckRenderer.transform.position.z - 0.2f); }

        // Escala para que la carta ocupe el mismo recuadro que el mazo
        Vector3 target = Vector3.one;
        if (sp != null && _deckRenderer != null)
        {
            Vector2 want = _deckRenderer.bounds.size;
            Vector2 have = sp.bounds.size;
            float s = Mathf.Min(want.x / Mathf.Max(0.0001f, have.x), want.y / Mathf.Max(0.0001f, have.y));
            target = new Vector3(s, s, 1f);
        }
        var col = _cardGO.GetComponent<BoxCollider2D>();
        if (col != null && sp != null) { col.size = sp.bounds.size; col.offset = sp.bounds.center; }

        if (_cardTarget != null) _cardTarget.SetBaseScale(target);
        var click = _cardGO.GetComponent<RoomCardClick>();
        if (click != null) click.baseScale = target;
        SwapDeckTargetable();
        _cardGO.SetActive(true);
        _cardGO.transform.DOKill();
        // Volteo: la carta se "da vuelta" (ancho 0 -> 1)
        _cardGO.transform.localScale = new Vector3(0f, target.y, 1f);
        _cardGO.transform.DOScale(target, 0.35f).SetEase(Ease.OutBack).SetUpdate(true).SetLink(_cardGO);
        RebuildButtons(newRoom);
    }

    // ---------------------------------------------------------------- Botones de habilidades

    private void RebuildButtons(CardData room)
    {
        foreach (var b in _buttons) if (b != null) Destroy(b.gameObject);
        _buttons.Clear();
        if (room == null || room.abilities == null || room.abilities.Count == 0) { if (_buttonsRoot != null) _buttonsRoot.gameObject.SetActive(false); return; }
        if (!EnsureButtonsRoot()) return;
        _buttonsRoot.gameObject.SetActive(true);
        for (int i = 0; i < room.abilities.Count; i++)
        {
            var a = room.abilities[i];
            if (a == null) continue;
            int idx = i;
            _buttons.Add(AddCostButton(a, () => { Debug.Log($"[RoomUI][DIAG] Botón de habilidad {idx} pulsado"); if (GameManager.Instance != null) GameManager.Instance.UseRoomAbilityFromUI(idx); }));
        }
    }

    private void UpdateButtons()
    {
        if (_buttons.Count == 0 || _shown == null || _buttonsRoot == null || _cardGO == null || !_cardGO.activeSelf) return;
        var gm = GameManager.Instance;
        // Mientras la cadena está en pantalla (el costo ya se pagó y el efecto se está resolviendo) los botones se ocultan; vuelven al terminar
        bool chainOnScreen = gm != null && (gm.IsDiceRolling || gm.IsDeckRearrangeActive || gm.DeckPeekInProgress || gm.Chain.IsRunning || gm.Chain.IsResolving || gm.Chain.IsWindowOpen || GameManager.TreasureRevealActive || (ChainUI.Instance != null && ChainUI.Instance.IsActive));
        if (_buttonsRoot.gameObject.activeSelf == chainOnScreen)
        {
            // Al ocultarse los botones con el mouse encima no llega el PointerExit: los textos de ayuda se cierran a mano
            foreach (var tr in _buttonsRoot.GetComponentsInChildren<Transform>(true))
                if (tr != null && tr.name == "Tooltip") tr.gameObject.SetActive(false);
            _buttonsRoot.gameObject.SetActive(!chainOnScreen);
        }
        if (chainOnScreen) return;
        bool myTurn = gm != null && NetworkPrototypeHelper.IsMyTurn();
        for (int i = 0; i < _buttons.Count; i++)
        {
            if (_buttons[i] == null) continue;
            _buttons[i].interactable = myTurn && gm.CanUseRoomAbility(gm.GetCurrentPlayer(), i);
        }
        // Debajo de la carta, siguiendo su posición en pantalla
        var cam = Camera.main;
        if (cam != null && _cardSR != null)
        {
            var b = _cardSR.bounds;
            Vector3 sp = cam.WorldToScreenPoint(new Vector3(b.max.x, b.center.y, 0f)); // a la derecha de la carta: no tapa la cadena
            var canvasRT = _buttonsRoot.parent as RectTransform;
            var canvas = canvasRT != null ? canvasRT.GetComponentInParent<Canvas>() : null;
            if (canvasRT != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRT, sp, canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null, out var local))
                _buttonsRoot.anchoredPosition = local + new Vector2(10f, 0f);
        }
    }

    private bool EnsureButtonsRoot()
    {
        if (_buttonsRoot != null) return true;
        // Los botones van en el canvas principal del juego (no en el overlay de la vista previa de la habitación): un
        // canvas Overlay se dibuja SIEMPRE encima de todo, y tapaba los paneles (almas globales, descarte...). Como
        // primer hijo del canvas principal, cualquier panel que se abra queda por encima.
        Transform parent = null;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.previewContainer != null)
        {
            var c = CardPreviewUI.Instance.previewContainer.GetComponentInParent<Canvas>(true);
            if (c != null) parent = c.rootCanvas.transform;
        }
        if (parent == null)
        {
            if (!EnsureOverlay()) return false;
            parent = _overlay.transform;
        }

        var go = new GameObject("RoomAbilityButtons", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _buttonsRoot = go.GetComponent<RectTransform>();
        _buttonsRoot.SetParent(parent, false);
        _buttonsRoot.SetAsFirstSibling();
        _buttonsRoot.anchorMin = _buttonsRoot.anchorMax = new Vector2(0.5f, 0.5f);
        _buttonsRoot.pivot = new Vector2(0f, 0.5f);
        var v = go.GetComponent<VerticalLayoutGroup>();
        v.spacing = 6f;
        v.childAlignment = TextAnchor.MiddleLeft;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = false;
        v.childForceExpandHeight = false;
        var fit = go.GetComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        return true;
    }

    private static Sprite LoadSprite(string path, string fallback = null)
    {
        var sp = Resources.Load<Sprite>(path);
        if (sp == null && fallback != null) sp = Resources.Load<Sprite>(fallback);
        return sp;
    }

    /// <summary>Botón compacto según el costo: amarillo con moneda (monedas), rojo con corazón (vida), dorso de Loot (descartar Loot).</summary>
    private Button AddCostButton(ItemAbility a, UnityEngine.Events.UnityAction onClick)
    {
        Color bg; Sprite icon; bool lootBack = false; string number = "";
        switch (a.costType)
        {
            case ItemActivationCostType.PayCoins:
                bg = new Color(0.98f, 0.78f, 0.12f, 1f);
                icon = LoadSprite("Elementos/coin_icon", "Elementos/Icon_Small_WhiteOutline_Coin");
                number = a.costAmount.ToString();
                break;
            case ItemActivationCostType.PayHealth:
                bg = new Color(0.85f, 0.15f, 0.15f, 1f);
                icon = LoadSprite("Elementos/monster_icon_heart");
                number = a.costAmount.ToString();
                break;
            case ItemActivationCostType.DiscardLoot:
                bg = new Color(0.16f, 0.16f, 0.22f, 0.95f);
                icon = LoadSprite("Cards/Back/Loot_Back");
                lootBack = true;
                number = "x" + a.costAmount;
                break;
            default:
                bg = new Color(0.8f, 0.55f, 0.15f, 1f);
                icon = null;
                number = string.IsNullOrEmpty(a.label) ? "Usar" : a.label;
                break;
        }
        if (a.buttonIcon != null) // Bomb Bum: icono de bomba en lugar del de costo
        {
            bg = new Color(0.22f, 0.22f, 0.26f, 0.95f);
            icon = a.buttonIcon; lootBack = false; number = "";
        }

        var go = new GameObject("RoomAbilityBtn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button),
            typeof(LayoutElement), typeof(HorizontalLayoutGroup));
        go.transform.SetParent(_buttonsRoot, false);
        var img = go.GetComponent<Image>();
        img.color = bg;
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        var cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
        cb.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        cb.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.75f);
        btn.colors = cb;
        btn.onClick.AddListener(onClick);
        var le = go.GetComponent<LayoutElement>();
        le.preferredHeight = lootBack ? 58f : 48f;
        le.minWidth = 84f;
        var h = go.GetComponent<HorizontalLayoutGroup>();
        bool iconOnly = icon != null && number.Length == 0; // solo icono (Eternal Chest, Bomb Bum): centrado, sin hueco del número
        h.padding = iconOnly ? new RectOffset(11, 11, 4, 4) : new RectOffset(10, 12, 4, 4);
        h.spacing = 6f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = false;
        h.childForceExpandHeight = false;

        if (icon != null)
        {
            var igo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            igo.transform.SetParent(go.transform, false);
            var iimg = igo.GetComponent<Image>();
            iimg.sprite = icon;
            iimg.preserveAspect = true;
            iimg.raycastTarget = false;
            var ile = igo.GetComponent<LayoutElement>();
            ile.preferredWidth = lootBack ? 30f : 34f;
            ile.preferredHeight = lootBack ? 42f : 34f;
        }

        var tgo = new GameObject("Number", typeof(RectTransform), typeof(LayoutElement));
        tgo.transform.SetParent(go.transform, false);
        var t = tgo.AddComponent<TextMeshProUGUI>();
        t.text = number;
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = icon != null ? 30f : 20f;
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;
        var tle = tgo.GetComponent<LayoutElement>();
        tle.preferredWidth = icon != null ? (number.Length == 0 ? 0f : Mathf.Max(22f, number.Length * 20f)) : Mathf.Max(120f, number.Length * 12f);
        tle.preferredHeight = 36f;
        if (iconOnly) tgo.SetActive(false);

        // Al pasar el mouse se explica qué hace (nombre de la habilidad)
        if (!string.IsNullOrEmpty(a.label))
        {
            var tip = new GameObject("Tooltip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            tip.transform.SetParent(go.transform, false);
            tip.GetComponent<LayoutElement>().ignoreLayout = true;
            var trt = tip.GetComponent<RectTransform>();
            trt.anchorMin = trt.anchorMax = new Vector2(1f, 0.5f);
            trt.pivot = new Vector2(0f, 0.5f);
            trt.anchoredPosition = new Vector2(10f, 0f);
            trt.sizeDelta = new Vector2(Mathf.Max(160f, a.label.Length * 13f + 24f), 40f);
            var tbg = tip.GetComponent<Image>();
            tbg.color = new Color(0f, 0f, 0f, 0.88f);
            tbg.raycastTarget = false;
            var lgo = new GameObject("Text", typeof(RectTransform));
            lgo.transform.SetParent(tip.transform, false);
            var lrt = lgo.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(8f, 2f); lrt.offsetMax = new Vector2(-8f, -2f);
            var lt = lgo.AddComponent<TextMeshProUGUI>();
            lt.text = a.label;
            lt.alignment = TextAlignmentOptions.Center;
            lt.fontSize = 20f;
            lt.color = Color.white;
            lt.raycastTarget = false;
            lt.textWrappingMode = TextWrappingModes.NoWrap;
            tip.SetActive(false);

            var trig = go.AddComponent<EventTrigger>();
            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => tip.SetActive(true));
            trig.triggers.Add(enter);
            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => tip.SetActive(false));
            trig.triggers.Add(exit);
            var click = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
            click.callback.AddListener(_ => tip.SetActive(false));
            trig.triggers.Add(click);
        }
        return btn;
    }

    // ---------------------------------------------------------------- Canvas propio + preview horizontal

    private bool EnsureOverlay()
    {
        if (_overlay != null) return true;
        var go = new GameObject("RoomUICanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        _overlay = go.GetComponent<Canvas>();
        _overlay.renderMode = RenderMode.ScreenSpaceOverlay;
        _overlay.sortingOrder = 5000; // por encima de la cadena, la preview normal y demás interfaces
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        return true;
    }

    /// <summary>Vista previa de una habitación: la carta en horizontal, con su proporción real. Clic fuera o ESC la cierra.</summary>
    private bool PointerOverPreviewAttack()
    {
        if (_previewAttackBtn == null || !_previewAttackBtn.gameObject.activeInHierarchy || !Input.GetMouseButtonDown(0)) return false;
        return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)_previewAttackBtn.transform, Input.mousePosition, null); // canvas overlay: sin cámara
    }

    private void EnsurePreviewAttackButton()
    {
        if (_previewAttackBtn != null || _previewRoot == null) return;
        var go = new GameObject("AttackBtn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(_previewRoot, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(260f, 72f);
        var img = go.GetComponent<Image>();
        img.color = new Color(0.8f, 0.12f, 0.12f, 1f);
        _previewAttackBtn = go.GetComponent<Button>();
        _previewAttackBtn.targetGraphic = img;
        var cb = _previewAttackBtn.colors;
        cb.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.75f);
        _previewAttackBtn.colors = cb;
        _previewAttackBtn.onClick.AddListener(() => { var a = _onPreviewAttack; HidePreview(); a?.Invoke(); });
        var tgo = new GameObject("Label", typeof(RectTransform));
        tgo.transform.SetParent(go.transform, false);
        var trt = (RectTransform)tgo.transform;
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
        var t = tgo.AddComponent<TextMeshProUGUI>();
        t.text = "ATACAR";
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = 36f;
        t.color = Color.white;
        t.raycastTarget = false;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;
    }

    /// <summary>Vista previa de Gus (habitación que se ataca): la de habitación, con el botón ATACAR debajo (onAttack null = sin botón).</summary>
    public void ShowPreview(CardData room, float autoHideSeconds, System.Action onAttack, bool attackInteractable)
    {
        ShowPreview(room, autoHideSeconds);
        if (_previewRoot == null) return;
        _onPreviewAttack = onAttack;
        if (onAttack == null) { if (_previewAttackBtn != null) _previewAttackBtn.gameObject.SetActive(false); return; }
        EnsurePreviewAttackButton();
        if (_previewAttackBtn == null) return;
        float cardH = _previewImage != null ? _previewImage.rectTransform.sizeDelta.y : 700f;
        ((RectTransform)_previewAttackBtn.transform).anchoredPosition = new Vector2(0f, -(cardH * 0.5f + 60f));
        _previewAttackBtn.interactable = attackInteractable;
        _previewAttackBtn.gameObject.SetActive(true);
        _previewAttackBtn.transform.SetAsLastSibling();
    }

    public void ShowPreview(CardData room, float autoHideSeconds = 0f)
    {
        _onPreviewAttack = null;
        if (_previewAttackBtn != null) _previewAttackBtn.gameObject.SetActive(false);
        if (room == null || !EnsureOverlay()) return;
        _autoHideAt = autoHideSeconds > 0f ? Time.unscaledTime + autoHideSeconds : -1f;
        if (_previewRoot == null)
        {
            var rootGO = new GameObject("RoomPreview", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            _previewRoot = rootGO.GetComponent<RectTransform>();
            _previewRoot.SetParent(_overlay.transform, false);
            _previewRoot.anchorMin = Vector2.zero; _previewRoot.anchorMax = Vector2.one;
            _previewRoot.offsetMin = Vector2.zero; _previewRoot.offsetMax = Vector2.zero;
            var bg = rootGO.GetComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.55f);
            var btn = rootGO.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => { if (Time.unscaledTime - _previewOpenedAt > 0.15f) HidePreview(); });

            // Borde negro alrededor de la carta
            var borderGO = new GameObject("Border", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            borderGO.transform.SetParent(_previewRoot, false);
            _previewBorder = borderGO.GetComponent<RectTransform>();
            _previewBorder.anchorMin = _previewBorder.anchorMax = new Vector2(0.5f, 0.5f);
            _previewBorder.pivot = new Vector2(0.5f, 0.5f);
            _previewBorder.anchoredPosition = Vector2.zero;
            var borderImg = borderGO.GetComponent<Image>();
            borderImg.color = Color.black;
            borderImg.raycastTarget = false;

            var imgGO = new GameObject("Card", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            imgGO.transform.SetParent(_previewRoot, false);
            var rt = imgGO.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            _previewImage = imgGO.GetComponent<Image>();
            _previewImage.preserveAspect = true;
            _previewImage.raycastTarget = false;
        }

        Sprite sp = room.frontSprite;
        if (sp == null && !string.IsNullOrEmpty(room.frontSpritePath)) sp = Resources.Load<Sprite>(room.frontSpritePath);
        _previewImage.sprite = sp;
        float aspect = sp != null ? sp.rect.width / Mathf.Max(1f, sp.rect.height) : 1.4f;
        float h = 700f;
        float w = h * aspect;
        if (w > 1300f) { w = 1300f; h = w / aspect; }
        _previewImage.rectTransform.sizeDelta = new Vector2(w, h);
        if (_previewBorder != null) _previewBorder.sizeDelta = new Vector2(w + 20f, h + 20f);
        RefreshPreviewGoals(room, false);

        if (_previewClosing) { _previewClosing = false; _previewImage.rectTransform.DOKill(); if (_previewBorder != null) _previewBorder.DOKill(); }
        bool alreadyShown = _previewRoot.gameObject.activeSelf && _previewShownRoom == room; // misma habitación a la vista: sin volver a animar
        _previewShownRoom = room;
        _previewOpenedAt = Time.unscaledTime;
        _previewRoot.gameObject.SetActive(true);
        _previewRoot.SetAsLastSibling();
        if (alreadyShown) return;
        _previewImage.rectTransform.DOKill();
        _previewImage.rectTransform.localScale = Vector3.one * 0.85f;
        _previewImage.rectTransform.DOScale(1f, 0.18f).SetEase(Ease.OutBack).SetUpdate(true).SetLink(_previewImage.gameObject);
        if (_previewBorder != null) { _previewBorder.DOKill(); _previewBorder.localScale = Vector3.one * 0.85f; _previewBorder.DOScale(1f, 0.18f).SetEase(Ease.OutBack).SetUpdate(true).SetLink(_previewBorder.gameObject); }
    }

    public void HidePreview()
    {
        _autoHideAt = -1f;
        if (_previewRoot == null || !_previewRoot.gameObject.activeSelf || _previewClosing) return;
        // Misma salida que la vista previa de cartas: la carta se achica hacia adentro y recién entonces se cierra
        _previewClosing = true;
        _closingSince = Time.unscaledTime;
        _previewShownRoom = null;
        var root = _previewRoot;
        if (_previewAttackBtn != null) _previewAttackBtn.gameObject.SetActive(false);
        var img = _previewImage != null ? _previewImage.rectTransform : null;
        float dur = CardPreviewUI.Instance != null ? CardPreviewUI.Instance.animationDuration : 0.2f;
        System.Action done = () => { _previewClosing = false; if (root != null) root.gameObject.SetActive(false); };
        if (img == null) { done(); return; }
        img.DOKill();
        if (_previewBorder != null) { _previewBorder.DOKill(); _previewBorder.DOScale(0f, dur).SetEase(Ease.InBack).SetUpdate(true).SetLink(_previewBorder.gameObject); }
        img.DOScale(0f, dur).SetEase(Ease.InBack).SetUpdate(true).SetLink(img.gameObject).OnComplete(() => done());
    }

    private bool _previewClosing;
    private float _closingSince;

    // ---------------------------------------------------------------- Social Goals!: metas tachadas + barras de progreso (preview) y contador (tablero)

    // Posición de cada meta sobre la carta (fracción del ancho desde la izquierda / del alto desde arriba): inicio y fin del texto, renglón(es)
    private static readonly float[] GoalX0 = { 0.258f, 0.300f, 0.222f, 0.281f, 0.283f };
    private static readonly float[] GoalX1 = { 0.760f, 0.700f, 0.792f, 0.678f, 0.721f };
    private static readonly float[][] GoalRows = { new[] { 0.416f }, new[] { 0.501f }, new[] { 0.575f, 0.621f }, new[] { 0.691f }, new[] { 0.771f } };
    private const int GoalWithoutBar = 2; // la meta 3 (dar monedas) no lleva barra

    private RectTransform _goalsRoot;
    private readonly List<RectTransform>[] _goalStrikes = new List<RectTransform>[GameManager.SocialGoalCount];
    private readonly RectTransform[] _goalBars = new RectTransform[GameManager.SocialGoalCount];
    private readonly Image[] _goalFills = new Image[GameManager.SocialGoalCount];
    private readonly TextMeshProUGUI[] _goalLabels = new TextMeshProUGUI[GameManager.SocialGoalCount];
    private readonly int[] _goalShown = new int[GameManager.SocialGoalCount];
    private TextMeshPro _goalBadge;
    private SpriteRenderer _goalBadgeCircle;

    private void HandleSocialGoalsChanged(int packed)
    {
        if (IsPreviewOpen && _previewShownRoom != null) RefreshPreviewGoals(_previewShownRoom, true);
    }

    private static bool IsSocialGoals(CardData room) => room != null && room.roomPassive == RoomPassive.SocialGoals;

    private void EnsureGoalsOverlay()
    {
        if (_goalsRoot != null || _previewImage == null) return;
        var go = new GameObject("SocialGoals", typeof(RectTransform));
        go.transform.SetParent(_previewImage.transform, false);
        _goalsRoot = (RectTransform)go.transform;
        _goalsRoot.anchorMin = Vector2.zero; _goalsRoot.anchorMax = Vector2.one;
        _goalsRoot.offsetMin = Vector2.zero; _goalsRoot.offsetMax = Vector2.zero;
        var font = Resources.Load<TMP_FontAsset>("Fonts/boi SDF");
        for (int g = 0; g < GameManager.SocialGoalCount; g++)
        {
            _goalStrikes[g] = new List<RectTransform>();
            foreach (float row in GoalRows[g])
            {
                var s = new GameObject($"Strike{g + 1}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                s.transform.SetParent(_goalsRoot, false);
                var rt = (RectTransform)s.transform;
                rt.anchorMin = new Vector2(GoalX0[g] - 0.012f, 1f - row);
                rt.anchorMax = new Vector2(GoalX1[g] + 0.012f, 1f - row);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.sizeDelta = new Vector2(0f, 6f);
                rt.anchoredPosition = Vector2.zero;
                var img = s.GetComponent<Image>();
                img.color = Color.black;
                img.raycastTarget = false;
                s.SetActive(false);
                _goalStrikes[g].Add(rt);
            }
            if (g == GoalWithoutBar) continue;
            // Barra pequeña a la derecha de la meta, con "n/m" encima
            var bar = new GameObject($"Bar{g + 1}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bar.transform.SetParent(_goalsRoot, false);
            var brt = (RectTransform)bar.transform;
            brt.anchorMin = brt.anchorMax = new Vector2(GoalX1[g] + 0.02f, 1f - GoalRows[g][0] - 0.012f);
            brt.pivot = new Vector2(0f, 0.5f);
            brt.sizeDelta = new Vector2(78f, 12f);
            var bimg = bar.GetComponent<Image>();
            bimg.color = new Color(0.1f, 0.1f, 0.1f, 0.85f);
            bimg.raycastTarget = false;
            var fill = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            fill.transform.SetParent(brt, false);
            var frt = (RectTransform)fill.transform;
            frt.anchorMin = new Vector2(0f, 0f); frt.anchorMax = new Vector2(0f, 1f);
            frt.pivot = new Vector2(0f, 0.5f);
            frt.offsetMin = new Vector2(2f, 2f); frt.offsetMax = new Vector2(2f, -2f);
            var fimg = fill.GetComponent<Image>();
            fimg.color = new Color(0.3f, 0.85f, 0.3f, 1f);
            fimg.raycastTarget = false;
            var lab = new GameObject("Count", typeof(RectTransform));
            lab.transform.SetParent(brt, false);
            var lrt = (RectTransform)lab.transform;
            lrt.anchorMin = new Vector2(0f, 1f); lrt.anchorMax = new Vector2(1f, 1f);
            lrt.pivot = new Vector2(0.5f, 0f);
            lrt.sizeDelta = new Vector2(0f, 26f);
            lrt.anchoredPosition = new Vector2(0f, 1f);
            var t = lab.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = 22f;
            t.alignment = TextAlignmentOptions.Center;
            t.color = Color.black;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            _goalBars[g] = brt;
            _goalFills[g] = fimg;
            _goalLabels[g] = t;
            bar.SetActive(false);
        }
    }

    /// <summary>Preview: tacha las metas completadas y muestra la barra de las que avanzaron (solo si avanzaron y aún no están completas).</summary>
    private void RefreshPreviewGoals(CardData room, bool animate)
    {
        bool social = IsSocialGoals(room) && GameManager.Instance != null && GameManager.Instance.CurrentRoom == room; // la del descarte no muestra progreso
        if (!social) { if (_goalsRoot != null) _goalsRoot.gameObject.SetActive(false); return; }
        EnsureGoalsOverlay();
        if (_goalsRoot == null) return;
        _goalsRoot.gameObject.SetActive(true);
        _goalsRoot.SetAsLastSibling();
        var gm = GameManager.Instance;
        for (int g = 0; g < GameManager.SocialGoalCount; g++)
        {
            int n = gm != null ? gm.SocialGoalProgress(g) : 0;
            int target = GameManager.SocialGoalTargets[g];
            bool done = n >= target;
            bool wasDone = _goalShown[g] >= target;
            bool advanced = n != _goalShown[g];
            _goalShown[g] = n;
            foreach (var s in _goalStrikes[g])
            {
                if (s == null) continue;
                s.DOKill();
                s.gameObject.SetActive(done);
                if (done && animate && !wasDone) { s.localScale = new Vector3(0f, 1f, 1f); s.DOScaleX(1f, 0.35f).SetEase(Ease.OutCubic).SetUpdate(true).SetLink(s.gameObject); }
                else s.localScale = Vector3.one;
            }
            var bar = _goalBars[g];
            if (bar == null) continue;
            bool showBar = n > 0 && !done;
            bar.gameObject.SetActive(showBar);
            if (!showBar) continue;
            _goalLabels[g].text = $"{n}/{target}";
            float inner = Mathf.Max(0f, bar.sizeDelta.x - 4f);
            var frt = _goalFills[g].rectTransform;
            float w = inner * Mathf.Clamp01(n / (float)target);
            frt.DOKill();
            if (animate && advanced) frt.DOSizeDelta(new Vector2(w, frt.sizeDelta.y), 0.3f).SetEase(Ease.OutCubic).SetUpdate(true).SetLink(frt.gameObject);
            else frt.sizeDelta = new Vector2(w, frt.sizeDelta.y);
            if (animate && advanced) { bar.DOKill(true); bar.DOPunchScale(Vector3.one * 0.15f, 0.3f, 6, 0.6f).SetUpdate(true).SetLink(bar.gameObject); }
        }
    }

    /// <summary>Tablero: contador de metas completadas sobre la carta de Social Goals (aparece desde la primera).</summary>
    private void UpdateGoalBadge()
    {
        var gm = GameManager.Instance;
        int done = gm != null && IsSocialGoals(_shown) ? gm.SocialGoalsCompleted : 0;
        bool show = done > 0 && _cardGO != null && _cardGO.activeSelf && _cardSR != null && _cardSR.enabled && _cardSR.sprite != null;
        if (!show) { if (_goalBadge != null && _goalBadge.gameObject.activeSelf) _goalBadge.gameObject.SetActive(false); return; }
        if (_goalBadge == null)
        {
            var go = new GameObject("SocialGoalsBadge");
            _goalBadge = go.AddComponent<TextMeshPro>();
            _goalBadge.alignment = TextAlignmentOptions.Center;
            _goalBadge.color = Color.white;
            _goalBadge.fontStyle = FontStyles.Bold;
            _goalBadge.rectTransform.sizeDelta = new Vector2(10f, 10f);
            var mat = _goalBadge.fontMaterial;
            mat.EnableKeyword(ShaderUtilities.Keyword_Outline);
            mat.SetColor(ShaderUtilities.ID_OutlineColor, Color.black);
            mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.35f);
            mat.SetFloat(ShaderUtilities.ID_OutlineSoftness, 0f);
            _goalBadge.UpdateMeshPadding();
            var circle = new GameObject("Circle");
            circle.transform.SetParent(go.transform, false);
            _goalBadgeCircle = circle.AddComponent<SpriteRenderer>();
            _goalBadgeCircle.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
            _goalBadgeCircle.color = new Color(0.15f, 0.6f, 0.2f, 0.9f);
        }
        if (!_goalBadge.gameObject.activeSelf) _goalBadge.gameObject.SetActive(true);
        var b = _cardSR.bounds;
        float diameter = Mathf.Min(b.size.x, b.size.y) * 0.42f;
        // Esquina superior derecha de la carta
        _goalBadge.transform.position = new Vector3(b.max.x - diameter * 0.45f, b.max.y - diameter * 0.45f, _cardGO.transform.position.z - 0.5f);
        _goalBadge.fontSize = Mathf.Max(1.5f, diameter * 4f);
        _goalBadgeCircle.transform.localScale = new Vector3(diameter, diameter, 1f);
        _goalBadgeCircle.transform.localPosition = new Vector3(0f, 0f, 0.01f);
        _goalBadgeCircle.sortingLayerID = _cardSR.sortingLayerID;
        _goalBadgeCircle.sortingOrder = _cardSR.sortingOrder + 19;
        var r = _goalBadge.GetComponent<Renderer>();
        if (r != null) { r.sortingLayerID = _cardSR.sortingLayerID; r.sortingOrder = _cardSR.sortingOrder + 20; }
        string text = $"{done}/{GameManager.SocialGoalsNeeded}";
        if (_goalBadge.text != text)
        {
            bool grew = !string.IsNullOrEmpty(_goalBadge.text);
            _goalBadge.text = text;
            if (grew) { _goalBadge.transform.DOKill(true); _goalBadge.transform.DOPunchScale(Vector3.one * 0.35f, 0.4f, 6, 0.6f).SetUpdate(true).SetLink(_goalBadge.gameObject); }
        }
    }

    /// <summary>Pulso rojo sobre la carta de la habitación (Tax for the Mighty: no te deja atacar por las monedas).</summary>
    public void PulseDenied()
    {
        if (_cardSR == null || _cardGO == null || !_cardGO.activeSelf) return;
        var sr = _cardSR;
        var t = _cardGO.transform;
        sr.DOKill(true);
        t.DOKill(true);
        var red = new Color(1f, 0.25f, 0.25f, 1f);
        var seq = DOTween.Sequence().SetLink(_cardGO).SetUpdate(true);
        for (int i = 0; i < 2; i++)
        {
            seq.Append(sr.DOColor(red, 0.12f));
            seq.Append(sr.DOColor(Color.white, 0.18f));
        }
        t.DOPunchScale(Vector3.one * 0.08f, 0.5f, 6, 0.6f).SetUpdate(true).SetLink(_cardGO);
    }

    /// <summary>Clic sobre la carta de habitación: vista previa grande.</summary>
    private class RoomCardClick : MonoBehaviour
    {
        public Vector3 baseScale = Vector3.one;
        private const float HoverFactor = 1.08f;
        private bool _hovered;

        private static bool Targeting => TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting;

        // Hover como la tienda: crece un poco al pasar el mouse
        private void OnMouseEnter()
        {
            if (PanelMinimizeUtil.IsPointerOverBlockingPanel() || Targeting) return;
            _hovered = true;
            transform.DOKill();
            transform.DOScale(baseScale * HoverFactor, 0.15f).SetEase(Ease.OutSine).SetUpdate(true).SetLink(gameObject);
        }

        private void OnMouseExit()
        {
            if (!_hovered) return;
            _hovered = false;
            transform.DOKill();
            transform.DOScale(baseScale, 0.15f).SetEase(Ease.OutSine).SetUpdate(true).SetLink(gameObject);
        }

        private void OnDisable() { _hovered = false; }

        private void OnMouseDown()
        {
            // Solo bloquea un panel visible o UI clicable bajo el puntero (antes cualquier imagen/texto invisible encima, p.ej. un aviso
            // de espera, también bloqueaba y la habitación dejaba de abrirse)
            if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
            if (CardPreviewUI.IsPreviewSuppressed()) return;
            var room = GameManager.Instance != null ? GameManager.Instance.CurrentRoom : null;
            if (room != null && CardPreviewUI.Instance != null) CardPreviewUI.Instance.ShowCardData(room, false, null);
        }
    }
}
