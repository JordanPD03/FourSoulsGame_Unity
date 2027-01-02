using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Vista de la cadena de efectos (estilo Yu-Gi-Oh): cada eslabón es una carta numerada en una fila centrada
/// (1 = el primero que se declaró, a la izquierda), unidas por eslabones de cadena. Al resolverse (de la última a la
/// primera) la carta se agranda y brilla, y luego se desvanece y se va; las canceladas muestran una X roja. También
/// muestra la ventana de respuesta (botón Pasar) y sirve para ELEGIR un eslabón objetivo (cartas de cancelar).
/// Escucha solo los eventos de GameManager, así que funciona igual en el servidor y en los clientes (donde los
/// eventos llegan reflejados por red). Se crea en runtime (sin prefab) y se adjunta al GameManager.
/// </summary>
public class ChainUI : MonoBehaviour
{
    public static ChainUI Instance { get; private set; }

    // Medidas de las cartas (el panel entero se reduce si hay muchas)
    private const float CardW = 150f;
    private const float CardH = 210f;
    private const float LinkSpacing = 44f;
    private const float ResolveHighlightSeconds = 1.6f; // lo que se ve la carta "resolviéndose" antes de irse
    private static readonly Color GoldGlow = new Color(1f, 0.85f, 0.2f, 1f);
    private static readonly Color SelectGlow = new Color(0.35f, 0.85f, 1f, 1f);

    private class CardView
    {
        public RectTransform container;
        public LayoutElement layout;
        public RectTransform body;
        public CanvasGroup group;
        public Image cardImage;
        public Outline glow;
        public Image flash;
        public Image connector;
        public TextMeshProUGUI number;
        public TextMeshProUGUI rollText;
        public TextMeshProUGUI status;
        public GameObject xMark;
        public Tween pulse;
        public bool glowSelect;   // el brillo actual es el de "elegible" (azul), no el de resolución (dorado)
        public bool busy;         // resolviéndose o yéndose: sin hover
        public bool collapsed;
    }

    private class Entry
    {
        public int id;
        public int number;
        public ChainLinkKind kind;
        public ChainLinkState state;
        public CardData card;
        public CardData sourceCard;   // tiradas: la carta que las originó
        public string ownerName;
        public int sides;
        public int rollValue;
        public int rollCategory;        // tiradas: 0 positivo (verde), 1 ataque (rojo), 2 negativo (morado), 3 recompensa (amarillo)
        public float resolvingAt = -1f;
        public float outroAt = -1f;     // cuándo debe empezar a irse (-1 = todavía no se resolvió)
        public bool outroDone;
        public bool holding;      // último eslabón en resolverse: se queda en el panel hasta que éste desaparezca
        public int pendingRoll;          // valor nuevo de un reroll, que se muestra al terminar la animación del dado
        public float pendingRollAt = -1f;
        public CardView view;
        // Bufos a la tirada: cada valor nuevo se muestra tras la animación (salto + flecha verde/roja); se aplican en orden
        public readonly List<int> buffTargets = new List<int>();
        public bool buffAnimating;
        public float buffQueuedAt;
    }

    // ---- Animación de bufo/debufo sobre una tirada ----
    private const float RollBuffAnimSeconds = 0.75f;
    private static float s_rollBuffHoldUntil;
    /// <summary>Mientras se ve la animación de un bufo sobre una tirada, la cadena espera antes de seguir (VisualHold).</summary>
    public static bool RollBuffAnimating => Time.unscaledTime < s_rollBuffHoldUntil;

    private static readonly System.Text.RegularExpressions.Regex s_preBuffRx =
        new System.Text.RegularExpressions.Regex(@"\((\d+)([+-]\d+) de bufos\)");

    private void QueueRollBuff(Entry e, int target)
    {
        int last = e.buffTargets.Count > 0 ? e.buffTargets[e.buffTargets.Count - 1] : e.rollValue;
        if (target == last) return;
        if (e.buffTargets.Count == 0 && !e.buffAnimating) e.buffQueuedAt = Time.unscaledTime;
        e.buffTargets.Add(target);
        s_rollBuffHoldUntil = Mathf.Max(s_rollBuffHoldUntil, Time.unscaledTime + 1.5f); // tope de seguridad: nunca retiene la cadena más de eso
    }

    /// <summary>Procesa los bufos pendientes: con la cadena a la vista se animan de a uno; oculta por el jugador (minimizada) se aplican al instante.</summary>
    private void TickRollBuffs(bool otherHidden)
    {
        bool any = false;
        foreach (var e in _entries)
        {
            if (e == null || (e.buffTargets.Count == 0 && !e.buffAnimating)) continue;
            any = true;
            if (e.buffAnimating) continue;
            bool canShow = e.view != null && !e.view.busy && !_minimized && _rootGroup.alpha > 0.95f;
            bool expired = Time.unscaledTime - e.buffQueuedAt > 4.5f;
            if (!canShow && (_minimized || e.view == null || expired))
            {
                ApplyRollValue(e, e.buffTargets[e.buffTargets.Count - 1]);
                e.buffTargets.Clear();
                continue;
            }
            if (!canShow || otherHidden) continue;
            int target = e.buffTargets[0];
            e.buffTargets.RemoveAt(0);
            PlayRollBuffAnim(e, target);
        }
        if (!any) s_rollBuffHoldUntil = 0f;
    }

    private void PlayRollBuffAnim(Entry e, int target)
    {
        int delta = target - e.rollValue;
        bool up = delta >= 0;
        e.buffAnimating = true;
        e.buffQueuedAt = Time.unscaledTime;
        s_rollBuffHoldUntil = Mathf.Max(s_rollBuffHoldUntil, Time.unscaledTime + RollBuffAnimSeconds + 0.2f);
        var cv = e.view;
        AudioManager.Play(up ? "thumbs up" : "thumbs down", 1f, 0.02f, 0.1f); // mismo sonido que los bufos / debufos
        var link = cv.container.gameObject;

        // la carta del dado da un saltito
        cv.body.DOKill(true);
        cv.body.DOPunchAnchorPos(new Vector2(0f, 22f), 0.35f, 4, 0.4f).SetUpdate(true).SetLink(link);

        // flecha verde hacia arriba (roja hacia abajo si resta) que se desplaza y desaparece
        var arrowRt = NewRect("RollBuffArrow", cv.body, typeof(CanvasRenderer), typeof(Image));
        arrowRt.anchorMin = arrowRt.anchorMax = new Vector2(0.78f, 0.55f);
        arrowRt.sizeDelta = new Vector2(38f, 48f);
        arrowRt.localRotation = up ? Quaternion.identity : Quaternion.Euler(0f, 0f, 180f);
        var img = arrowRt.GetComponent<Image>();
        img.sprite = UiShapes.ArrowUp();
        img.raycastTarget = false;
        var col = up ? new Color(0.35f, 1f, 0.4f) : new Color(1f, 0.35f, 0.35f);
        img.color = new Color(col.r, col.g, col.b, 0f);
        var outline = arrowRt.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.8f);
        outline.effectDistance = new Vector2(2f, -2f);
        float dir = up ? 1f : -1f;
        arrowRt.anchoredPosition = new Vector2(0f, -20f * dir);
        var seq = DOTween.Sequence().SetUpdate(true).SetLink(arrowRt.gameObject);
        seq.Append(img.DOFade(1f, 0.12f));
        seq.Join(arrowRt.DOAnchorPosY(70f * dir, RollBuffAnimSeconds).SetEase(Ease.OutCubic));
        seq.Insert(RollBuffAnimSeconds * 0.55f, img.DOFade(0f, RollBuffAnimSeconds * 0.45f));
        seq.OnComplete(() => { if (arrowRt != null) Destroy(arrowRt.gameObject); });

        // el número cambia justo en el salto (punto más alto del saltito)
        bool applied = false;
        DOVirtual.DelayedCall(0.08f, () =>
        {
            applied = true;
            e.rollValue = target; // sin ApplyRollValue: su DOKill cortaría el salto a mitad de camino
            RefreshRollText(e);
            if (_title != null) { _title.transform.DOKill(true); _title.transform.DOPunchScale(Vector3.one * 0.12f, 0.3f, 8, 0.8f).SetUpdate(true); }
        })
            .SetUpdate(true).SetLink(link).OnKill(() => { if (!applied) { applied = true; e.rollValue = target; RefreshRollText(e); } });
        // terminada la animación (la flecha), puede venir el siguiente bufo
        DOVirtual.DelayedCall(RollBuffAnimSeconds, () =>
        {
            e.buffAnimating = false;
            e.buffQueuedAt = Time.unscaledTime;
        }).SetUpdate(true).SetLink(link).OnKill(() => { e.buffAnimating = false; });
    }

    private struct Option
    {
        public string label;
        public Action invoke;
        public PlayerData player;
    }

    private GameManager _gm;
    private RectTransform _root;
    private CanvasGroup _rootGroup;
    private TextMeshProUGUI _title;
    private TextMeshProUGUI _hint;
    private RectTransform _strip;
    private RectTransform _connectorLayer; // detrás de las cartas: las cadenas pasan por debajo
    private RectTransform _buttonsRow;
    private readonly List<Entry> _entries = new List<Entry>();
    private readonly List<GameObject> _buttonObjs = new List<GameObject>();
    private bool _shown;
    private bool _resolvingPhase;
    private readonly HashSet<int> _passedPlayers = new HashSet<int>(); // jugadores locales que ya pasaron en esta ronda
    private readonly Dictionary<int, float> _noOptionsSince = new Dictionary<int, float>(); // jugador local -> desde cuándo no tiene nada que jugar (pasa solo)
    private float _hideAt = -1f;
    private bool _closing;
    private float _diceBusyUntil = -1f; // mientras dura la animación del dado de un reroll, la cadena se oculta
    private int _sig;
    private int _lastVisibleCount = -1;

    // Minimizar: clic en un espacio vacío fuera del panel la oculta; el botón de cadena (arriba a la izquierda) la reabre
    private bool _minimized;
    private RectTransform _toggleRoot;
    /// <summary>¿Se ve el botón de la cadena? (el de almas globales se corre debajo de él).</summary>
    public bool ToggleVisible => _toggleRoot != null && _toggleRoot.gameObject.activeInHierarchy;
    private TextMeshProUGUI _toggleCount;
    private static Sprite s_chainIcon;

    // Selección de eslabón (cartas de cancelar)
    private bool _selecting;
    public bool IsSelecting => _selecting;
    private Action<int> _onLinkChosen;

    private static Sprite s_chainSprite;
    private static bool s_chainIsCustom;

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        _gm = GameManager.Instance;
        if (_gm == null) return;
        _gm.OnChainLinkAdded += HandleLinkAdded;
        _gm.OnChainWindowOpened += HandleWindowOpened;
        _gm.OnChainLinkResolving += HandleLinkResolving;
        _gm.OnChainLinkCancelled += HandleLinkCancelled;
        _gm.OnChainLinkResolved += HandleLinkResolved;
        _gm.OnChainClosed += HandleClosed;
        _gm.OnChainRollChanged += HandleRollChanged;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_gm == null) return;
        _gm.OnChainLinkAdded -= HandleLinkAdded;
        _gm.OnChainWindowOpened -= HandleWindowOpened;
        _gm.OnChainLinkResolving -= HandleLinkResolving;
        _gm.OnChainLinkCancelled -= HandleLinkCancelled;
        _gm.OnChainLinkResolved -= HandleLinkResolved;
        _gm.OnChainClosed -= HandleClosed;
        _gm.OnChainRollChanged -= HandleRollChanged;
    }

    // ---------------------------------------------------------------- Eventos

    private void HandleLinkAdded(ChainLink l, int position)
    {
        _minimized = false; // actividad nueva: se vuelve a mostrar
        _passedPlayers.Clear(); // un eslabón nuevo reabre la ronda: todos pueden volver a responder
        if (_closing) { _closing = false; if (_root != null) { _root.DOKill(); _root.localScale = Vector3.one; } _hideAt = 1f; }
        if (_hideAt > 0f) { _entries.Clear(); ClearStrip(); _hideAt = -1f; _resolvingPhase = false; _lastVisibleCount = -1; }
        EnsureUI();
        var e = new Entry
        {
            id = l.id, kind = l.kind, state = ChainLinkState.Pending, card = l.card, sourceCard = l.sourceCard,
            ownerName = l.owner != null ? l.owner.playerName : "", sides = l.sides, rollValue = l.rollValue, rollCategory = l.rollCategory,
        };
        // Tirada con bufos que ya se tenían al tirar ("Tirada: 5 (4+1 de bufos)"): se muestra el dado sin bufos y el bufo se suma con su animación
        if (l.kind == ChainLinkKind.Roll && !string.IsNullOrEmpty(l.label))
        {
            var m = s_preBuffRx.Match(l.label);
            if (m.Success && int.TryParse(m.Groups[1].Value, out int raw) && raw != l.rollValue)
            {
                e.rollValue = raw;
                QueueRollBuff(e, l.rollValue);
            }
        }
        // Siempre a la derecha: la cadena resuelve de derecha a izquierda y solo se apila encima. La posición del servidor
        // no sirve aquí: la tira aún muestra eslabones ya resueltos (desvaneciéndose) y quedaba insertado a su izquierda.
        int idx = _entries.Count;
        _entries.Insert(idx, e);
        for (int i = 0; i < _entries.Count; i++) _entries[i].number = i + 1;
        if (_strip != null)
        {
            e.view = CreateView(e);
            e.view.container.SetSiblingIndex(idx);
            e.view.body.localScale = Vector3.zero;
            e.view.body.DOScale(1f, 0.3f).SetEase(Ease.OutBack).SetUpdate(true).SetLink(e.view.container.gameObject);
        }
        RefreshNumbers();
        RefreshConnectors();
        // Una sola jugada sin respuesta posible no merece mostrarse: se muestra con ventana o con 2+ eslabones
        if (_entries.Count >= 2) Show();
        UpdatePanelScale();
        _sig = 0;
    }

    private void HandleWindowOpened(float seconds)
    {
        _minimized = false;
        _passedPlayers.Clear(); // ventana nueva (p.ej. reabierta tras un reroll): todos pueden responder de nuevo
        Show();
        _sig = 0;
        // Diagnóstico: por qué el/los jugadores locales pueden o no responder
        foreach (var p in _gm.GetAllPlayers())
        {
            if (p != null && IsLocallyControlled(p)) Debug.Log($"[ChainUI][DIAG] Ventana abierta. {_gm.ExplainLootPermission(p)}, opciones={CollectOptionsFor(p)} [{OptionLabelsFor(p)}]");
        }
    }

    private string OptionLabelsFor(PlayerData p)
    {
        var labels = new List<string>();
        foreach (var o in CollectOptions()) if (o.player == p) labels.Add(o.label);
        return string.Join(" | ", labels);
    }

    private int CollectOptionsFor(PlayerData p)
    {
        int n = 0;
        foreach (var o in CollectOptions()) if (o.player == p) n++;
        return n;
    }

    private void HandleLinkResolving(ChainLink l)
    {
        // Jugada sin cadena visible (nadie podía responder): igual se muestra la carta un momento para que todos sepan qué se usó
        if (!_shown && l != null && l.card != null && l.kind != ChainLinkKind.Roll) AnnounceSilentLink(l.card);
        _resolvingPhase = true;
        var e = Find(l.id);
        if (e == null) return;
        e.state = ChainLinkState.Resolving;
        e.resolvingAt = Time.unscaledTime;
        var cv = e.view;
        if (cv != null)
        {
            cv.busy = true;
            SetGlow(cv, true, false);
            cv.body.DOKill();
            cv.body.DOScale(1.2f, 0.2f).SetEase(Ease.OutBack).SetUpdate(true).SetLink(cv.container.gameObject);
            if (cv.flash != null)
            {
                cv.flash.DOKill();
                cv.flash.color = new Color(1f, 1f, 1f, 0f);
                var s = DOTween.Sequence().SetUpdate(true).SetLink(cv.container.gameObject);
                s.Append(cv.flash.DOFade(0.7f, 0.1f));
                s.Append(cv.flash.DOFade(0f, 0.25f));
            }
        }
        _sig = 0;
    }

    private Coroutine _silentAnnounce;
    private void AnnounceSilentLink(CardData card)
    {
        var prev = CardPreviewUI.Instance;
        if (prev == null || CardPreviewUI.BoardInputLocked || CardPreviewUI.LocalPanelOpen) return; // no tapar un panel en el que estoy decidiendo
        // Las habitaciones usan su propia vista previa (RoomUI): se muestran y ocultan por ahí
        if (card.cardType == CardType.Room)
        {
            var room = RoomUI.Instance;
            if (room == null || room.IsPreviewOpen || prev.IsPreviewShowing) return;
            room.ShowPreview(card, 2f); // RoomUI la cierra sola (la corrutina de ChainUI muere si el panel de la cadena se oculta)
            return;
        }
        if (prev.IsPreviewShowing && prev.LastShownData != null && prev.LastShownData.cardId == card.cardId) return; // ya se está viendo (aviso de carta usada)
        if (prev.IsPreviewShowing) return; // alguien está mirando otra carta: no se la cambiamos
        prev.ShowCardData(card);
        if (_silentAnnounce != null) StopCoroutine(_silentAnnounce);
        _silentAnnounce = StartCoroutine(HideSilentAnnounce(card));
    }

    private System.Collections.IEnumerator HideSilentAnnounce(CardData card)
    {
        yield return new WaitForSecondsRealtime(2f);
        if (card != null && card.cardType == CardType.Room)
        {
            if (RoomUI.Instance != null && RoomUI.Instance.IsPreviewOpen) RoomUI.Instance.HidePreview();
            _silentAnnounce = null;
            yield break;
        }
        var prev = CardPreviewUI.Instance;
        if (prev != null && prev.IsPreviewShowing && prev.LastShownData == card) prev.HidePreview();
        _silentAnnounce = null;
    }

    private void HandleLinkCancelled(ChainLink l)
    {
        var e = Find(l.id);
        if (e == null) return;
        e.state = ChainLinkState.Cancelled;
        ShowCancelledMark(e);
        _sig = 0;
    }

    private void HandleLinkResolved(ChainLink l, ChainLinkState state)
    {
        var e = Find(l.id);
        if (e == null) return;
        e.state = state;
        var cv = e.view;
        if (state == ChainLinkState.Cancelled) ShowCancelledMark(e);
        else if (state == ChainLinkState.Fizzled && cv != null)
        {
            cv.cardImage.color = new Color(0.5f, 0.5f, 0.5f, 1f);
            if (cv.status != null) { cv.status.text = "SIN EFECTO"; cv.status.gameObject.SetActive(true); }
        }
        // Resolving y Resolved llegan juntos (la resolución es síncrona): se deja ver el brillo un momento antes de irse
        e.outroAt = e.resolvingAt > 0f ? e.resolvingAt + ResolveHighlightSeconds : Time.unscaledTime + 0.35f;
        _sig = 0;
    }

    private void HandleClosed()
    {
        _passedPlayers.Clear();
        if (_shown) _hideAt = Time.unscaledTime + 1.0f; // dejar ver el resultado un momento
        else { _entries.Clear(); ClearStrip(); }
        _resolvingPhase = false;
        EndSelection(false);
        _sig = 0;
    }

    private void HandleRollChanged(int linkId, int newValue, bool wasReroll)
    {
        var e = Find(linkId);
        float wait = 0f;
        if (wasReroll)
        {
            var l = _gm.Chain.FindLink(linkId);
            if (l != null) _gm.PlayDiceAnimation(l.sides, newValue);
            wait = _gm.DiceAnimationSeconds;
        }
        if (e != null)
        {
            if (wasReroll) { e.buffTargets.Clear(); } // tirada nueva: los bufos pendientes ya vienen incluidos
            if (!wasReroll && e.pendingRollAt > 0f) { e.pendingRoll = newValue; } // todavía se ve el dado del reroll: se muestra junto con él
            else if (!wasReroll && e.kind == ChainLinkKind.Roll && newValue > 0) { QueueRollBuff(e, newValue); } // +N / -N durante la cadena: con animación
            else if (wait > 0f)
            {
                // Reroll: el nuevo resultado se muestra recién cuando termina la animación del dado (y la cadena
                // se oculta mientras tanto para no tapar el dado)
                e.pendingRoll = newValue;
                e.pendingRollAt = Time.unscaledTime + wait;
                _diceBusyUntil = Mathf.Max(_diceBusyUntil, e.pendingRollAt);
            }
            else
            {
                ApplyRollValue(e, newValue);
            }
        }
        _sig = 0;
    }

    private void ApplyRollValue(Entry e, int value)
    {
        e.rollValue = value;
        RefreshRollText(e);
        if (e.view != null && !e.view.busy)
        {
            e.view.body.DOKill();
            e.view.body.localScale = Vector3.one;
            e.view.body.DOPunchScale(Vector3.one * 0.2f, 0.3f, 8, 0.8f).SetUpdate(true).SetLink(e.view.container.gameObject);
        }
        if (_title != null)
        {
            _title.transform.DOKill(true);
            _title.transform.DOPunchScale(Vector3.one * 0.12f, 0.3f, 8, 0.8f).SetUpdate(true);
        }
    }

    private Entry Find(int id)
    {
        foreach (var e in _entries) if (e.id == id) return e;
        return null;
    }

    // ---------------------------------------------------------------- Selección de eslabón

    /// <summary>Pide elegir uno de los eslabones pendientes (carta de cancelar). ESC cancela.</summary>
    private ChainLinkKind[] _selectKinds;
    private float _otherHiddenUntil; // tipos elegibles (null = cualquiera cancelable)

    private bool KindSelectable(Entry e) => _selectKinds == null || _selectKinds.Length == 0 || Array.IndexOf(_selectKinds, e.kind) >= 0;

    // Selección entre eslabones concretos (p.ej. qué tirada modifica un efecto): ignora si se pueden cancelar
    private HashSet<int> _selectIds;
    private Action _onSelectCanceled;
    private string _selectHint;

    /// <summary>Elige uno de los eslabones 'ids' (pendientes) directamente en la cadena. ESC = onCanceled.</summary>
    public void BeginLinkSelectionAmong(IEnumerable<int> ids, Action<int> onChosen, Action onCanceled, string hint = null)
    {
        BeginLinkSelection(onChosen);
        _selectIds = new HashSet<int>(ids);
        _onSelectCanceled = onCanceled;
        _selectHint = hint;
    }

    /// <summary>
    /// Elegir una tirada en la cadena (Book of Belial, +1/-1, D6... con varias tiradas). values/owners: las candidatas en el orden
    /// de la decisión; se emparejan con los eslabones de tirada pendientes que muestra este panel (vale en host y clientes).
    /// onIndex recibe el índice de la candidata elegida. false si no se pudieron emparejar todas.
    /// </summary>
    public bool BeginRollPick(int[] values, string[] owners, Action<int> onIndex, Action onCanceled, string hint)
    {
        if (values == null || values.Length == 0) return false;
        var ids = MatchRollEntries(values, owners) ?? MatchRollEntries(values, null);
        if (ids == null) return false;
        BeginLinkSelectionAmong(ids, id => onIndex?.Invoke(Mathf.Max(0, ids.IndexOf(id))), onCanceled, hint);
        return true;
    }

    private List<int> MatchRollEntries(int[] values, string[] owners)
    {
        var ids = new List<int>();
        for (int k = 0; k < values.Length; k++)
        {
            int found = -1;
            for (int i = _entries.Count - 1; i >= 0; i--) // de la más reciente a la más antigua, como la decisión
            {
                var e = _entries[i];
                if (e == null || e.kind != ChainLinkKind.Roll || e.state != ChainLinkState.Pending || ids.Contains(e.id)) continue;
                if (e.rollValue != values[k]) continue;
                if (owners != null && !string.IsNullOrEmpty(owners[k]) && e.ownerName != owners[k]) continue;
                found = e.id; break;
            }
            if (found < 0) return null;
            ids.Add(found);
        }
        return ids;
    }

    /// <summary>Se cerró la decisión (respondió por red o se agotó el tiempo): termina la selección de tirada sin avisar.</summary>
    public static void CancelAmongSelectionIfActive()
    {
        var ui = Instance;
        if (ui != null && ui._selecting && ui._selectIds != null) ui.EndSelection(false);
    }

    private bool IsEntrySelectable(Entry e)
    {
        if (e == null || e.state != ChainLinkState.Pending) return false;
        if (_selectIds != null) return _selectIds.Contains(e.id);
        return !IsRoomEntry(e) && ChainLink.IsCancellable(e.kind, e.card) && KindSelectable(e);
    }

    public void BeginLinkSelection(Action<int> onChosen, ChainLinkKind[] kinds = null)
    {
        _selectIds = null;
        _onSelectCanceled = null;
        _selectHint = null;
        _selectKinds = kinds;
        _minimized = false;
        EnsureUI();
        if (_root == null) return;
        Show();
        _selecting = true;
        _onLinkChosen = onChosen;
        _sig = 0;
    }

    private void EndSelection(bool notifyCancel)
    {
        if (!_selecting) return;
        _selecting = false;
        _onLinkChosen = null;
        var cancel = _onSelectCanceled;
        bool among = _selectIds != null;
        _selectIds = null;
        _onSelectCanceled = null;
        _selectHint = null;
        if (among) { if (notifyCancel) cancel?.Invoke(); }
        else if (notifyCancel) TargetingManager.NotifyUserCanceled();
        _sig = 0;
    }

    private void ChooseLink(int id)
    {
        var cb = _onLinkChosen;
        _selecting = false;
        _onLinkChosen = null;
        _selectIds = null;
        _onSelectCanceled = null;
        _selectHint = null;
        _sig = 0;
        cb?.Invoke(id);
    }

    /// <summary>Los eslabones de habitaciones no se pueden cancelar (ni elegir como objetivo).</summary>
    private static bool IsRoomEntry(Entry e) { return e != null && e.card != null && e.card.cardType == CardType.Room; }

    private void OnCardClicked(int id)
    {
        var e = Find(id);
        // Clic en una tirada: muestra la carta que la originó (monstruo, objeto, loot, habitación...)
        if (e != null && e.kind == ChainLinkKind.Roll && e.sourceCard != null && !_selecting && CardPreviewUI.Instance != null)
        {
            CardPreviewUI.Instance.ShowCardData(e.sourceCard);
            return;
        }
        // Fuera de una selección: clic en cualquier carta de la cadena = verla en grande (maldiciones, disparadores...)
        if (!_selecting)
        {
            if (e != null && e.card != null && CardPreviewUI.Instance != null && !CardPreviewUI.LocalPanelOpen) CardPreviewUI.Instance.ShowCardData(e.card);
            return;
        }
        if (!IsEntrySelectable(e)) return;
        ChooseLink(id);
    }

    // ---------------------------------------------------------------- Actualización

    private void Update()
    {
        if (_root == null || !_shown) return;

        // Gus en juego (su carta está encima del mazo de habitaciones): la cadena baja para no tapar su vida
        float wantY = MonsterSlotManager.Instance != null && MonsterSlotManager.Instance.RoomSlot != null ? 0.40f : 0.62f;
        if (!Mathf.Approximately(_root.anchorMin.y, wantY)) _root.anchorMin = _root.anchorMax = new Vector2(0.5f, wantY);

        if (_hideAt > 0f && Time.unscaledTime >= _hideAt)
        {
            // Cierre "hacia adentro": el panel se achica hacia su centro y recién entonces desaparece
            _hideAt = -1f;
            _closing = true;
            _root.DOKill();
            _root.DOScale(0f, 0.32f).SetEase(Ease.InBack).SetUpdate(true).SetLink(_root.gameObject)
                .OnComplete(() => { if (!_closing) return; _closing = false; _entries.Clear(); Hide(); });
        }

        if (_selecting && (ChatUI.EscPressed() || Input.GetMouseButtonDown(1))) EndSelection(true); // ESC o clic derecho = omitir

        // Mientras ESTE jugador elige un objetivo (bomba, Sleight of Hand...), la cadena se oculta para no tapar el tablero
        bool hideForTarget = !_selecting && TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting;
        // También se oculta mientras se ve la animación del dado de un reroll; al terminar aparece el nuevo resultado
        bool diceBusy = Time.unscaledTime < _diceBusyUntil || _gm.IsDiceRolling; // también la tirada normal: la cadena se desvanece y el dado empieza con la pantalla despejada
        foreach (var e in _entries)
        {
            if (e.pendingRollAt > 0f && Time.unscaledTime >= e.pendingRollAt)
            {
                e.pendingRollAt = -1f;
                ApplyRollValue(e, e.pendingRoll);
            }
        }
        // Mientras alguien ordena la cima de un mazo (Sleight of Hand) la cadena se oculta: se ve el aviso y la preview
        bool otherHidden = hideForTarget || diceBusy || CardDecisionPromptUI.IsOpen || _gm.DeckPeekInProgress || _gm.IsDeckRearrangeActive
            || GameManager.TreasureRevealActive // revelado de un tesoro ganado: la cadena no lo tapa
            || ShopMultiPicker.IsActive // Restock: entre clic y clic la selección se reabre; la cadena no debe asomarse
            || _gm.DetonatorVoteActive // votación de Remote Detonator: la cadena se oculta hasta que termine
            || _gm.IsLocalLootSelector // eligiendo cartas de la mano (descartar...): la cadena no tapa el aviso ni el abanico
            || _gm.OtherPlayerChoosingHand // otro jugador elige cartas de su mano (Bum Friend...): se ve su aviso
            || Time.unscaledTime < _gm.HandFlightHidesChainUntil; // una carta vuela de una mano a otra / a la cima del mazo
        if (_selecting) _minimized = false;
        // Al cerrarse una selección suele abrirse otra enseguida (elegir objeto -> dado / otra elección): sin este margen
        // la cadena asomaba un instante entre las dos (un "flash" en pantalla)
        if (otherHidden) _otherHiddenUntil = Time.unscaledTime + 0.25f;
        else if (Time.unscaledTime < _otherHiddenUntil && !_selecting) otherHidden = true;
        bool hidden = otherHidden || _minimized;
        TickRollBuffs(otherHidden);
        _rootGroup.alpha = Mathf.MoveTowards(_rootGroup.alpha, hidden ? 0f : 1f, Time.unscaledDeltaTime / 0.2f);
        _rootGroup.blocksRaycasts = !hidden && _rootGroup.alpha > 0.5f;
        KeepPreviewOnTop();
        UpdateToggle(!otherHidden);
        CheckMinimizeClick(hidden);

        RefreshTitle();
        TickOutros();
        UpdateSelectable();

        var options = _gm.Chain.IsWindowOpen ? CollectOptions() : new List<Option>();
        AutoPassWithoutOptions(options);
        int sig = _entries.Count * 131 + (_gm.Chain.IsWindowOpen ? 11 : 0) + (_selecting ? 7 : 0) + (_gm.Chain.IsWindowOpen ? 3 : 0) + _passedPlayers.Count * 17;
        foreach (var o in options) sig = sig * 31 + o.label.GetHashCode();
        if (sig != _sig)
        {
            _sig = sig;
            RebuildButtons(options);
        }
    }

    /// <summary>Cada cadena vive en una capa aparte (detrás de las cartas): se coloca en el hueco a la izquierda de su carta.</summary>
    private void LateUpdate()
    {
        if (_root == null || !_shown) return;
        foreach (var e in _entries)
        {
            var cv = e.view;
            if (cv == null || cv.collapsed || cv.connector == null || !cv.connector.gameObject.activeSelf) continue;
            var r = cv.container.rect;
            cv.connector.rectTransform.position = cv.container.TransformPoint(new Vector3(r.xMin - LinkSpacing * 0.5f, r.center.y, 0f));
        }
    }

    private void TickOutros()
    {
        foreach (var e in _entries)
        {
            if (e.outroDone || e.outroAt < 0f || Time.unscaledTime < e.outroAt) continue;
            // El último eslabón en resolverse NO se va: queda en el panel hasta que éste desaparezca (si no, el panel
            // se veía vacío un instante). Si llega un eslabón nuevo (p.ej. la tirada de un dado), recién ahí se retira.
            if (!HasOtherLiveEntry(e))
            {
                if (!e.holding)
                {
                    e.holding = true;
                    if (e.view != null) { SetGlow(e.view, false, false); e.view.busy = false; }
                }
                continue;
            }
            e.holding = false;
            e.outroDone = true;
            PlayOutro(e);
        }
    }

    private bool HasOtherLiveEntry(Entry self)
    {
        foreach (var o in _entries) if (o != self && !o.outroDone) return true;
        return false;
    }

    /// <summary>¿El panel de la cadena se ve ahora mismo en pantalla?</summary>
    public bool IsPanelVisible => _shown && _rootGroup != null && _rootGroup.alpha > 0.02f;

    /// <summary>¿Hay una cadena en pantalla (aunque esté minimizada o desvaneciéndose)?</summary>
    public bool IsActive => _shown;

    /// <summary>Si hay una vista previa de carta abierta, se mantiene por encima del panel de la cadena.</summary>
    private void KeepPreviewOnTop()
    {
        if (_root != null && CardPreviewUI.Instance != null) CardPreviewUI.Instance.EnsureAbove(_root);
    }

    /// <summary>Resalta (azul) las cartas pendientes mientras se elige un eslabón objetivo.</summary>
    private void UpdateSelectable()
    {
        foreach (var e in _entries)
        {
            var cv = e.view;
            if (cv == null || cv.busy || cv.collapsed) continue;
            bool want = _selecting && IsEntrySelectable(e);
            bool has = cv.glow != null && cv.glow.enabled && cv.glowSelect;
            if (want && !has) SetGlow(cv, true, true);
            else if (!want && has) SetGlow(cv, false, true);
        }
    }

    private void RefreshTitle()
    {
        if (_title == null) return;
        var chain = _gm.Chain;
        if (_selecting) _title.text = _selectIds != null ? "Elige una tirada" : "Elige un eslabón";
        else if (chain.IsWindowOpen) _title.text = "Cadena - ventana de respuesta";
        else if (_resolvingPhase) _title.text = "Resolviendo la cadena...";
        else _title.text = "Cadena";
    }

    private static bool IsLocallyControlled(PlayerData p)
    {
        if (p == null) return false;
        if (!NetworkPrototypeHelper.IsNetworked) return true;
        var bridge = NetworkGameBridge.Instance;
        return bridge != null && bridge.LocalPlayerIndex == p.playerId;
    }

    /// <summary>Lo que los jugadores controlados por este proceso pueden jugar ahora en respuesta.</summary>
    private List<Option> CollectOptions()
    {
        var list = new List<Option>();
        foreach (var p in _gm.GetAllPlayers())
        {
            if (p == null || p.health <= 0 || !IsLocallyControlled(p)) continue;
            AddAbilityOptions(list, p, p.activeItems);
            AddAbilityOptions(list, p, p.passiveItems);
            if (_gm.CanPlayLoot(p))
            {
                foreach (var c in p.hand)
                {
                    if (c == null || c.cardType != CardType.Loot || !_gm.LootUsableInResponse(p, c) || !_gm.CanPlayLootCard(p, c)) continue;
                    var card = c; var player = p;
                    list.Add(new Option { player = p, label = $"Jugar {card.cardName}", invoke = () => PlayLoot(player, card) });
                }
            }
        }
        return list;
    }

    private void AddAbilityOptions(List<Option> list, PlayerData p, List<CardData> items)
    {
        foreach (var item in items)
        {
            if (item == null || item.abilities == null) continue;
            for (int i = 0; i < item.abilities.Count; i++)
            {
                var a = item.abilities[i];
                if (a == null || !a.usableInResponse || !_gm.CanActivateAbility(p, item, i)) continue;
                string cost = a.costType == ItemActivationCostType.PayCounters ? $" (gasta {a.costAmount})" : "";
                string name = string.IsNullOrEmpty(a.label) ? "Usar" : a.label;
                var player = p; var it = item; int idx = i;
                list.Add(new Option { player = p, label = $"{item.cardName}: {name}{cost}", invoke = () => UseAbility(player, it, idx) });
            }
        }
    }

    private void UseAbility(PlayerData p, CardData item, int idx)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.RequestUseAbilityServerRpc(item.cardId, idx);
        else _gm.RequestUseAbility(p, item, idx);
        _sig = 0;
    }

    private void PlayLoot(PlayerData p, CardData card)
    {
        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            int handIndex = p.hand.IndexOf(card);
            if (handIndex >= 0) NetworkGameBridge.Instance?.RequestPlayCardServerRpc(handIndex, card.cardId);
        }
        else
        {
            _gm.RequestPlayCard(p, card);
        }
        _sig = 0;
    }

    /// <summary>Un jugador local sin nada que jugar en la ventana pasa solo (tras una pausa corta, por si el estado aún se está sincronizando).</summary>
    private void AutoPassWithoutOptions(List<Option> options)
    {
        if (!_gm.Chain.IsWindowOpen || _selecting) { _noOptionsSince.Clear(); return; }
        foreach (var p in _gm.GetAllPlayers())
        {
            if (p == null || p.health <= 0 || !IsLocallyControlled(p)) continue;
            bool has = options.Exists(o => o.player == p);
            if (has || _passedPlayers.Contains(p.playerId)) { _noOptionsSince.Remove(p.playerId); continue; }
            if (!_noOptionsSince.TryGetValue(p.playerId, out var since)) { _noOptionsSince[p.playerId] = Time.unscaledTime; continue; }
            if (Time.unscaledTime - since >= 0.4f)
            {
                _noOptionsSince.Remove(p.playerId);
                Debug.Log($"[ChainUI][DIAG] {p.playerName}#{p.playerId} no tiene respuestas posibles: pasa automáticamente.");
                Pass(p);
            }
        }
    }

    private void Pass(PlayerData p)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) NetworkGameBridge.Instance?.PassChainServerRpc();
        else _gm.Chain.Pass(p);
        _passedPlayers.Add(p.playerId);
        _sig = 0;
    }

    // ---------------------------------------------------------------- Animaciones de las cartas

    private static void SetGlow(CardView cv, bool on, bool selectStyle)
    {
        if (cv == null || cv.glow == null) return;
        if (cv.pulse != null && cv.pulse.IsActive()) cv.pulse.Kill();
        cv.pulse = null;
        cv.glow.enabled = on;
        cv.glowSelect = on && selectStyle;
        if (!on) return;
        var color = selectStyle ? SelectGlow : GoldGlow;
        color.a = 1f;
        cv.glow.effectColor = color;
        var glow = cv.glow;
        cv.pulse = DOTween.To(() => glow.effectColor.a, a => { var c = glow.effectColor; c.a = a; glow.effectColor = c; }, 0.25f, 0.4f)
            .SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetUpdate(true).SetLink(cv.container.gameObject);
    }

    private void ShowCancelledMark(Entry e)
    {
        var cv = e.view;
        if (cv == null || cv.xMark == null || cv.xMark.activeSelf) return;
        cv.cardImage.color = new Color(0.45f, 0.45f, 0.45f, 1f);
        SetGlow(cv, false, false);
        cv.xMark.SetActive(true);
        cv.xMark.transform.localScale = Vector3.one * 2.6f;
        cv.xMark.transform.DOScale(1f, 0.25f).SetEase(Ease.OutBack).SetUpdate(true).SetLink(cv.container.gameObject);
    }

    private void PlayOutro(Entry e)
    {
        var cv = e.view;
        if (cv == null || cv.collapsed) return;
        cv.busy = true;
        SetGlow(cv, false, false);
        bool cancelled = e.state == ChainLinkState.Cancelled;
        var seq = DOTween.Sequence().SetUpdate(true).SetLink(cv.container.gameObject);
        if (cancelled) seq.Append(cv.body.DOShakeAnchorPos(0.3f, 14f, 24).SetUpdate(true));
        else if (cv.flash != null) seq.Append(cv.flash.DOFade(0.85f, 0.1f));
        seq.Append(cv.group.DOFade(0f, 0.3f));
        seq.Join(cv.body.DOScale(0.85f, 0.3f));
        if (!cancelled && cv.flash != null) seq.Join(cv.flash.DOFade(0f, 0.3f));
        if (cv.connector != null) seq.Join(cv.connector.DOFade(0f, 0.3f)); // "se rompe" la cadena
        var layout = cv.layout;
        seq.Append(DOTween.To(() => layout.preferredWidth, w => layout.preferredWidth = w, 0f, 0.2f));
        seq.OnComplete(() =>
        {
            cv.collapsed = true;
            if (cv.container != null) cv.container.gameObject.SetActive(false);
            if (cv.connector != null) cv.connector.gameObject.SetActive(false);
            RefreshConnectors();
            UpdatePanelScale();
        });
    }

    /// <summary>El panel entero se reduce si hay muchas cartas visibles, para que quepan en pantalla.</summary>
    private void UpdatePanelScale()
    {
        if (_root == null || _closing) return;
        int n = 0;
        foreach (var e in _entries) if (e.view != null && !e.view.collapsed) n++;
        if (n == _lastVisibleCount) return;
        _lastVisibleCount = n;
        float s = Mathf.Clamp(980f / (Mathf.Max(1, n) * (CardW + LinkSpacing)), 0.5f, 1f);
        _root.DOKill();
        _root.DOScale(s, 0.2f).SetUpdate(true).SetLink(_root.gameObject);
    }

    private void RefreshNumbers()
    {
        foreach (var e in _entries) if (e.view != null && e.view.number != null) e.view.number.text = e.number.ToString();
    }

    /// <summary>La primera carta visible no lleva conector a su izquierda; las demás sí.</summary>
    private void RefreshConnectors()
    {
        bool first = true;
        foreach (var e in _entries)
        {
            var cv = e.view;
            if (cv == null || cv.collapsed || cv.connector == null) continue;
            bool show = !first;
            first = false;
            if (cv.connector.gameObject.activeSelf == show) continue;
            cv.connector.gameObject.SetActive(show);
            if (show)
            {
                cv.connector.color = new Color(1f, 1f, 1f, 0f);
                cv.connector.DOFade(1f, 0.25f).SetDelay(0.15f).SetUpdate(true).SetLink(cv.container.gameObject);
            }
        }
    }

    // Colores de las tiradas por tipo: ataque rojo, efecto positivo verde, efecto negativo morado, recompensa amarillo
    private static Color RollDiceColor(int cat)
    {
        switch (cat)
        {
            case 1: return new Color(1f, 0.35f, 0.35f);
            case 2: return new Color(0.78f, 0.5f, 1f);
            case 3: return new Color(1f, 0.85f, 0.25f);
            default: return new Color(0.4f, 1f, 0.45f);
        }
    }

    private static Color RollBackColor(int cat)
    {
        switch (cat)
        {
            case 1: return new Color(0.42f, 0.07f, 0.07f, 0.96f);
            case 2: return new Color(0.26f, 0.09f, 0.4f, 0.96f);
            case 3: return new Color(0.42f, 0.33f, 0.04f, 0.96f);
            default: return new Color(0.07f, 0.33f, 0.1f, 0.96f);
        }
    }

    private void RefreshRollText(Entry e, CardView view = null)
    {
        var cv = view ?? e.view;
        if (cv == null || cv.rollText == null) return;
        cv.rollText.text = e.rollValue > 0 ? $"d{e.sides}\n<size=160%>{e.rollValue}</size>" : $"d{e.sides}";
    }

    // ---------------------------------------------------------------- UI runtime

    private void Show()
    {
        EnsureUI();
        if (_root == null) return;
        _shown = true;
        _hideAt = -1f;
        _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
        if (_toggleRoot != null && !HudMenuUI.IsDocked(_toggleRoot)) _toggleRoot.SetAsLastSibling();
    }

    private void Hide()
    {
        _shown = false;
        _closing = false;
        _minimized = false;
        if (_toggleRoot != null) _toggleRoot.gameObject.SetActive(false);
        if (_root != null) _root.gameObject.SetActive(false);
        ClearStrip();
        ClearButtons();
        _lastVisibleCount = -1;
        if (_root != null) _root.localScale = Vector3.one;
    }

    private void ClearStrip()
    {
        if (_connectorLayer != null)
            for (int i = _connectorLayer.childCount - 1; i >= 0; i--) Destroy(_connectorLayer.GetChild(i).gameObject);
        ClearStripCards();
    }

    private void ClearStripCards()
    {
        if (_strip == null) return;
        for (int i = _strip.childCount - 1; i >= 0; i--) Destroy(_strip.GetChild(i).gameObject);
    }

    private void RebuildButtons(List<Option> options)
    {
        ClearButtons();
        if (_hint != null)
        {
            if (_selecting) _hint.text = !string.IsNullOrEmpty(_selectHint) ? _selectHint : "Elige un eslabón de la cadena";
            else if (!_gm.Chain.IsWindowOpen) _hint.text = "";
            else _hint.text = "Esperando respuestas..."; // corto para todos (con o sin respuestas): el panel no se ensancha
        }
        if (_selecting)
        {
            // Leyenda de controles dentro del panel (clic = Seleccionar, clic derecho / ESC = Omitir)
            if (_buttonsRow != null)
            {
                var row = TargetingManager.BuildControlsHint(_buttonsRow, _hint != null ? _hint.font : null, "Omitir", out _, out _);
                _buttonObjs.Add(row.gameObject);
            }
            return;
        }

        // Sin botones por carta: el jugador elige directamente sus objetos (mesa) y su Loot (mano)
        // como siempre (preview > Usar / zona de la habilidad); acá solo se pasa.
        // Todos los jugadores vivos controlados por este proceso deben pasar (tengan o no algo que jugar)
        if (!_gm.Chain.IsWindowOpen) return;
        foreach (var p in _gm.GetAllPlayers())
        {
            if (p == null || p.health <= 0 || !IsLocallyControlled(p)) continue;
            bool alreadyPassed = _passedPlayers.Contains(p.playerId) || !options.Exists(o => o.player == p);
            if (alreadyPassed)
            {
                // Ya pasaste: botón gris, sin acción, hasta que respondan los demás o llegue un eslabón nuevo
                var waiting = CreateButton(options.Exists(o => o.player == p) ? "Esperando a los demás jugadores..." : "Sin respuestas posibles: pasando...", new Color(0.35f, 0.35f, 0.35f, 0.95f), () => { });
                waiting.GetComponent<Button>().interactable = false;
                _buttonObjs.Add(waiting);
                continue;
            }
            string text = NetworkPrototypeHelper.IsNetworked ? "Pasar" : $"Pasar ({p.playerName})";
            _buttonObjs.Add(CreateButton(text, new Color(0.6f, 0.2f, 0.2f, 0.95f), () => Pass(p)));
        }
    }

    private void ClearButtons()
    {
        foreach (var go in _buttonObjs) if (go != null) Destroy(go);
        _buttonObjs.Clear();
    }

    private void EnsureUI()
    {
        if (_root != null) return;

        Canvas canvas = null;
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.previewContainer != null)
            canvas = CardPreviewUI.Instance.previewContainer.GetComponentInParent<Canvas>(true);
        if (canvas == null) canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return;
        canvas = canvas.rootCanvas;

        var rootGO = new GameObject("ChainBanner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        _root = rootGO.GetComponent<RectTransform>();
        _root.SetParent(canvas.transform, false);
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.62f);
        _root.pivot = new Vector2(0.5f, 0.5f);
        _root.anchoredPosition = Vector2.zero;
        _rootGroup = rootGO.AddComponent<CanvasGroup>();
        var bg = rootGO.GetComponent<Image>();
        bg.color = new Color(0.02f, 0.02f, 0.03f, 0.96f); // fondo oscuro: la cadena no se pierde entre las cartas del tablero
        bg.raycastTarget = true; // la cadena tapa el tablero: lo que hay detrás no se puede seleccionar mientras esté visible
        var v = rootGO.GetComponent<VerticalLayoutGroup>();
        v.padding = new RectOffset(30, 30, 12, 14);
        v.spacing = 6f;
        v.childAlignment = TextAnchor.UpperCenter;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        var fit = rootGO.GetComponent<ContentSizeFitter>();
        fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Capa de conectores: ignora el layout y queda detrás de todo (primer hijo); LateUpdate coloca cada cadena en su hueco
        _connectorLayer = NewRect("Connectors", _root, typeof(LayoutElement));
        _connectorLayer.GetComponent<LayoutElement>().ignoreLayout = true;
        Stretch(_connectorLayer);
        _connectorLayer.SetAsFirstSibling();

        _title = CreateText(_root, "Title", 32f, 44f);

        var stripGO = new GameObject("Cards", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        _strip = stripGO.GetComponent<RectTransform>();
        _strip.SetParent(_root, false);
        var sh = stripGO.GetComponent<HorizontalLayoutGroup>();
        sh.spacing = LinkSpacing;
        sh.childAlignment = TextAnchor.MiddleCenter;
        sh.childControlWidth = true;
        sh.childControlHeight = true;
        sh.childForceExpandWidth = false;
        sh.childForceExpandHeight = false;
        var sle = stripGO.GetComponent<LayoutElement>();
        sle.minHeight = CardH + 20f;
        sle.minWidth = 300f;

        _hint = CreateText(_root, "Hint", 24f, 32f);

        var rowGO = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        _buttonsRow = rowGO.GetComponent<RectTransform>();
        _buttonsRow.SetParent(_root, false);
        var h = rowGO.GetComponent<HorizontalLayoutGroup>();
        h.spacing = 12f;
        h.childAlignment = TextAnchor.MiddleCenter;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = false;
        h.childForceExpandHeight = false;
        rowGO.GetComponent<LayoutElement>().minHeight = 4f;

        PanelMinimizeUtil.RegisterBlocker(_root, () => _rootGroup != null && _rootGroup.blocksRaycasts);
        BuildToggle(canvas);
        _root.gameObject.SetActive(false);
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, float size, float height)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = size;
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.richText = true;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;
        go.GetComponent<LayoutElement>().preferredHeight = height;
        return t;
    }

    private GameObject CreateButton(string text, Color color, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject("RespBtn", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(_buttonsRow, false);
        go.GetComponent<Image>().color = color;
        var le = go.GetComponent<LayoutElement>();
        le.preferredHeight = 52f;
        go.GetComponent<Button>().onClick.AddListener(onClick);

        var tgo = new GameObject("Label", typeof(RectTransform));
        tgo.transform.SetParent(go.transform, false);
        var rt = tgo.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(14f, 4f); rt.offsetMax = new Vector2(-14f, -4f);
        var t = tgo.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = 26f;
        t.color = Color.white;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        le.preferredWidth = Mathf.Max(150f, t.GetPreferredValues(text).x + 32f);
        return go;
    }

    // ---------------------------------------------------------------- Construcción de una carta

    private static RectTransform NewRect(string name, Transform parent, params Type[] components)
    {
        var types = new Type[components.Length + 1];
        types[0] = typeof(RectTransform);
        Array.Copy(components, 0, types, 1, components.Length);
        var go = new GameObject(name, types);
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        return rt;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
    }

    private static TextMeshProUGUI NewText(RectTransform parent, string name, float size, Color color)
    {
        var rt = NewRect(name, parent);
        Stretch(rt);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        t.alignment = TextAlignmentOptions.Center;
        t.fontSize = size;
        t.color = color;
        t.raycastTarget = false;
        t.richText = true;
        var outline = Resources.Load<Material>("Fonts/boi SDF Outline");
        if (outline != null) t.fontSharedMaterial = outline;
        return t;
    }

    private CardView CreateView(Entry e)
    {
        var cv = new CardView();
        cv.container = NewRect("ChainCard", _strip, typeof(LayoutElement));
        cv.layout = cv.container.GetComponent<LayoutElement>();
        cv.layout.preferredWidth = CardW;
        cv.layout.preferredHeight = CardH;

        // Cuerpo: lo que se anima (escala, desvanecido). El contenedor solo ocupa lugar en el layout.
        cv.body = NewRect("Body", cv.container, typeof(CanvasGroup));
        Stretch(cv.body);
        cv.group = cv.body.GetComponent<CanvasGroup>();

        // Imagen de la carta (o fondo oscuro si no hay sprite / es una tirada)
        var imgRt = NewRect("Card", cv.body, typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(EventTrigger));
        Stretch(imgRt);
        cv.cardImage = imgRt.GetComponent<Image>();
        Sprite sprite = null;
        if (e.kind != ChainLinkKind.Roll && e.card != null)
        {
            sprite = e.card.frontSprite;
            if (sprite == null && !string.IsNullOrEmpty(e.card.frontSpritePath)) sprite = Resources.Load<Sprite>(e.card.frontSpritePath);
        }
        if (sprite != null)
        {
            cv.cardImage.sprite = sprite;
            cv.cardImage.preserveAspect = true;
            cv.cardImage.color = Color.white;
        }
        else if (e.kind == ChainLinkKind.Roll)
        {
            cv.cardImage.color = RollBackColor(e.rollCategory); // fondo del color del tipo de tirada
        }
        else
        {
            cv.cardImage.color = new Color(0.12f, 0.12f, 0.18f, 0.96f);
        }
        var btn = imgRt.GetComponent<Button>();
        btn.targetGraphic = cv.cardImage;
        btn.transition = Selectable.Transition.None;
        int id = e.id;
        btn.onClick.AddListener(() => OnCardClicked(id));

        // Hover: agrandar un poco para leer la carta
        var trig = imgRt.GetComponent<EventTrigger>();
        var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enter.callback.AddListener(_ => HoverCard(cv, true));
        trig.triggers.Add(enter);
        var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        exit.callback.AddListener(_ => HoverCard(cv, false));
        trig.triggers.Add(exit);

        // Brillo (borde) para "resolviéndose" y "elegible"
        cv.glow = imgRt.gameObject.AddComponent<Outline>();
        cv.glow.effectDistance = new Vector2(5f, -5f);
        cv.glow.useGraphicAlpha = true;
        cv.glow.enabled = false;

        // Sin sprite de carta: nombre (o icono + valor si es una tirada)
        if (sprite == null)
        {
            if (e.kind == ChainLinkKind.Roll)
            {
                var diceSprite = Resources.Load<Sprite>("Elementos/icon_dice");
                if (diceSprite != null)
                {
                    var diceRt = NewRect("Dice", cv.body, typeof(CanvasRenderer), typeof(Image));
                    diceRt.anchorMin = diceRt.anchorMax = new Vector2(0.5f, 0.72f);
                    diceRt.sizeDelta = new Vector2(76f, 76f);
                    var di = diceRt.GetComponent<Image>();
                    di.sprite = diceSprite; di.preserveAspect = true; di.raycastTarget = false;
                    di.color = RollDiceColor(e.rollCategory);
                }
                cv.rollText = NewText(cv.body, "Roll", 34f, Color.white);
                cv.rollText.rectTransform.offsetMax = new Vector2(0f, -110f);
                cv.rollText.rectTransform.offsetMin = new Vector2(0f, 36f);
                RefreshRollText(e, cv);
            }
            else
            {
                var nameText = NewText(cv.body, "Name", 22f, Color.white);
                nameText.textWrappingMode = TextWrappingModes.Normal;
                nameText.text = e.card != null ? e.card.cardName : "";
            }
        }

        // Franja inferior con el nombre del jugador
        var strip = NewRect("OwnerStrip", cv.body, typeof(CanvasRenderer), typeof(Image));
        strip.anchorMin = new Vector2(0f, 0f); strip.anchorMax = new Vector2(1f, 0f);
        strip.pivot = new Vector2(0.5f, 0f);
        strip.sizeDelta = new Vector2(0f, 30f);
        var sImg = strip.GetComponent<Image>();
        sImg.color = new Color(0f, 0f, 0f, 0.7f);
        sImg.raycastTarget = false;
        var ownerText = NewText(strip, "Owner", 20f, Color.white);
        ownerText.text = e.ownerName;
        ownerText.textWrappingMode = TextWrappingModes.NoWrap;
        ownerText.overflowMode = TextOverflowModes.Ellipsis;

        // Insignia con el número de orden
        var badge = NewRect("Badge", cv.body, typeof(CanvasRenderer), typeof(Image));
        badge.anchorMin = badge.anchorMax = new Vector2(0f, 1f);
        badge.pivot = new Vector2(0.5f, 0.5f);
        badge.anchoredPosition = new Vector2(10f, -10f);
        badge.sizeDelta = new Vector2(46f, 46f);
        var bImg = badge.GetComponent<Image>();
        var circle = PlayerBoardDisplay.GetCounterCircleSprite();
        if (circle != null) bImg.sprite = circle;
        bImg.color = new Color(0.08f, 0.08f, 0.1f, 0.92f);
        bImg.raycastTarget = false;
        cv.number = NewText(badge, "Number", 30f, Color.white);

        // Estado: texto ("SIN EFECTO") y X roja de cancelado
        cv.status = NewText(cv.body, "Status", 24f, new Color(0.85f, 0.85f, 0.85f));
        cv.status.gameObject.SetActive(false);
        var x = NewText(cv.body, "X", 170f, new Color(0.9f, 0.08f, 0.08f));
        x.text = "X";
        x.fontStyle = FontStyles.Bold;
        cv.xMark = x.gameObject;
        cv.xMark.SetActive(false);

        // Destello blanco (por encima de todo)
        var flashRt = NewRect("Flash", cv.body, typeof(CanvasRenderer), typeof(Image));
        Stretch(flashRt);
        cv.flash = flashRt.GetComponent<Image>();
        cv.flash.color = new Color(1f, 1f, 1f, 0f);
        cv.flash.raycastTarget = false;

        // Conector de cadena en el hueco a la izquierda de esta carta (solo si no es la primera visible)
        var conRt = NewRect("Connector", _connectorLayer != null ? (Transform)_connectorLayer : cv.container, typeof(CanvasRenderer), typeof(Image));
        conRt.anchorMin = conRt.anchorMax = new Vector2(0.5f, 0.5f); // la posición real la pone LateUpdate
        conRt.pivot = new Vector2(0.5f, 0.5f);
        conRt.sizeDelta = new Vector2(LinkSpacing + 12f, (LinkSpacing + 12f) * 0.5f);
        cv.connector = conRt.GetComponent<Image>();
        cv.connector.sprite = GetChainSprite();
        // La cadena propia es larga y fina (pixel art): más ancha que el hueco, para que se "enganche" en las cartas
        if (s_chainIsCustom) conRt.sizeDelta = new Vector2(LinkSpacing + 36f, 30f);
        cv.connector.preserveAspect = true;
        cv.connector.raycastTarget = false;
        cv.connector.color = new Color(1f, 1f, 1f, 0f);
        conRt.gameObject.SetActive(false);

        return cv;
    }

    private void HoverCard(CardView cv, bool on)
    {
        if (cv == null || cv.busy || cv.collapsed) return;
        cv.body.DOKill();
        cv.body.DOScale(on ? 1.08f : 1f, 0.12f).SetUpdate(true).SetLink(cv.container.gameObject);
    }

    // ---------------------------------------------------------------- Minimizar / botón de cadena

    private void BuildToggle(Canvas canvas)
    {
        var go = new GameObject("ChainToggle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        _toggleRoot = go.GetComponent<RectTransform>();
        _toggleRoot.SetParent(canvas.transform, false);
        _toggleRoot.anchorMin = _toggleRoot.anchorMax = new Vector2(0f, 1f);
        _toggleRoot.pivot = new Vector2(0f, 1f);
        _toggleRoot.anchoredPosition = new Vector2(26f, -26f);
        _toggleRoot.sizeDelta = new Vector2(92f, 92f);
        var bg = go.GetComponent<Image>();
        bg.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        bg.color = new Color(0.06f, 0.06f, 0.1f, 0.92f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = bg;
        btn.onClick.AddListener(() => { _minimized = !_minimized; _sig = 0; });

        var iconRt = NewRect("Icon", _toggleRoot, typeof(CanvasRenderer), typeof(Image));
        iconRt.anchorMin = iconRt.anchorMax = new Vector2(0.5f, 0.5f);
        iconRt.sizeDelta = new Vector2(72f, 72f);
        var icon = iconRt.GetComponent<Image>();
        icon.sprite = GetChainIconSprite();
        icon.preserveAspect = true;
        icon.raycastTarget = false;

        // Círculo rojo con la cantidad de eslabones, en la esquina inferior derecha del icono
        var badgeRt = NewRect("Badge", _toggleRoot, typeof(CanvasRenderer), typeof(Image));
        badgeRt.anchorMin = badgeRt.anchorMax = new Vector2(1f, 0f);
        badgeRt.pivot = new Vector2(0.5f, 0.5f);
        badgeRt.anchoredPosition = new Vector2(-10f, 12f);
        badgeRt.sizeDelta = new Vector2(40f, 40f);
        var bImg = badgeRt.GetComponent<Image>();
        bImg.sprite = PlayerBoardDisplay.GetCounterCircleSprite();
        bImg.color = new Color(0.86f, 0.12f, 0.12f, 1f);
        bImg.raycastTarget = false;
        _toggleCount = NewText(badgeRt, "Count", 26f, Color.white);

        _toggleRoot.gameObject.SetActive(false);
        HudMenuUI.Dock(_toggleRoot, 0, canvas); // dentro del menú desplegable junto al temporizador
    }

    /// <summary>Tecla E: muestra / oculta el panel de la cadena (si hay una cadena en pantalla).</summary>
    public void ToggleMinimized()
    {
        if (!ToggleVisible) return;
        _minimized = !_minimized;
        _sig = 0;
    }

    /// <summary>El botón de la cadena se ve mientras haya una cadena en pantalla; el número es la cantidad de eslabones de ESA cadena.</summary>
    private void UpdateToggle(bool visible)
    {
        if (_toggleRoot == null) return;
        bool want = visible && _shown;
        if (_toggleRoot.gameObject.activeSelf != want) _toggleRoot.gameObject.SetActive(want);
        if (!want || _toggleCount == null) return;
        int n = 0;
        foreach (var e in _entries) if (e.view == null || !e.view.collapsed) n++;
        string txt = n.ToString();
        if (_toggleCount.text != txt) _toggleCount.text = txt;
    }

    private bool _previewWasOpen;

    /// <summary>
    /// Clic en un espacio vacío (ni UI interactiva ni objetos del tablero) fuera del panel: la cadena se minimiza.
    /// Si había una vista previa abierta, ese clic solo la cierra a ella (un segundo clic minimiza la cadena).
    /// </summary>
    private void CheckMinimizeClick(bool hidden)
    {
        bool previewOpen = PanelMinimizeUtil.IsAnyPreviewOpen();
        bool previewWasOpen = _previewWasOpen;
        _previewWasOpen = previewOpen;
        if (hidden || _selecting || _root == null || !Input.GetMouseButtonDown(0)) return;
        if (previewOpen || previewWasOpen) return;
        if (!PanelMinimizeUtil.IsEmptySpaceClick(_root, _toggleRoot)) return;
        _minimized = true;
        _sig = 0;
    }

    /// <summary>Icono de cadena: dos eslabones consecutivos y entrelazados en diagonal, pequeños y juntos; dibujado en código.</summary>
    private static Sprite GetChainIconSprite()
    {
        if (s_chainIcon != null) return s_chainIcon;
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color[n * n];
        // Dos eslabones seguidos sobre la misma diagonal, solapados en los extremos
        Vector2 c1 = new Vector2(26f, 26f), c2 = new Vector2(38f, 38f);
        Vector2 d1 = new Vector2(1f, 1f).normalized, d2 = d1; // ambos eslabones en el mismo sentido (diagonal)
        const float half = 6.5f, radius = 5.5f, stroke = 3.4f, outline = 1.5f;
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float fill = 0f, edge = 0f;
                for (int s = 0; s < 2; s++)
                {
                    Vector2 c = s == 0 ? c1 : c2, d = s == 0 ? d1 : d2;
                    Vector2 a = c - d * half, b = c + d * half;
                    Vector2 ab = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                    float dist = Mathf.Abs(Vector2.Distance(p, a + ab * t) - radius);
                    fill = Mathf.Max(fill, Mathf.Clamp01(stroke * 0.5f + 0.5f - dist));
                    edge = Mathf.Max(edge, Mathf.Clamp01(stroke * 0.5f + outline + 0.5f - dist));
                }
                Color c0 = Color.Lerp(new Color(0.05f, 0.05f, 0.08f, edge), new Color(0.88f, 0.9f, 0.97f, 1f), fill);
                c0.a = Mathf.Max(edge, fill);
                px[y * n + x] = c0;
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        s_chainIcon = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        return s_chainIcon;
    }

    /// <summary>Sprite de la cadena entre cartas: el propio de Resources si existe; si no, dos eslabones dibujados en código.</summary>
    private static Sprite GetChainSprite()
    {
        if (s_chainSprite != null) return s_chainSprite;
        // Sprite propio (Assets/Resources/Elementos/chain_link.png, importado como Sprite); si no existe se dibuja uno en código
        var custom = Resources.Load<Sprite>("Elementos/chain_link");
        if (custom != null) { s_chainSprite = custom; s_chainIsCustom = true; return s_chainSprite; }
        const int w = 96, h = 48;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color[w * h];
        // Dos "estadios" (rectángulos redondeados) huecos y solapados: halfW, halfH, radio y grosor del trazo
        Vector2[] centers = { new Vector2(32f, h * 0.5f), new Vector2(64f, h * 0.5f) };
        const float hx = 22f, hy = 13f, radius = 13f, stroke = 5.5f;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float alpha = 0f;
                foreach (var c in centers)
                {
                    float qx = Mathf.Abs(x + 0.5f - c.x) - (hx - radius);
                    float qy = Mathf.Abs(y + 0.5f - c.y) - (hy - radius);
                    float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude;
                    float d = outside + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius; // distancia con signo al borde
                    float a = Mathf.Clamp01(stroke * 0.5f + 0.5f - Mathf.Abs(d));
                    alpha = Mathf.Max(alpha, a);
                }
                px[y * w + x] = new Color(0.85f, 0.87f, 0.95f, alpha);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        s_chainSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        return s_chainSprite;
    }
}
