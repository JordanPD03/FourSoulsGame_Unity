using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Animación de orden de turnos al empezar una partida nueva (después de elegir personaje): la carta de cada jugador con su
/// nombre encima y un dado debajo; todos tiran, los empatados vuelven a tirar; las cartas se ordenan de izquierda a derecha
/// (1º, 2º...) y, cuando el servidor reasigna los asientos, cada carta vuela a su lugar en el tablero.
/// Los tiempos son fijos (SortDuration / PlaceDuration) para que el servidor sepa cuánto esperar.
/// </summary>
public class TurnOrderIntroUI : MonoBehaviour
{
    // ---- Tiempos (el servidor espera exactamente esto) ----
    private const float IntroTime = 1.1f;   // fundido + aparición de las cartas
    private const float RoundTime = 1.8f;   // una ronda de tiradas
    private const float SortTime = 0.7f;    // las cartas se acomodan
    private const float HoldTime = 1.0f;    // se queda mostrando el orden
    public const float PlaceDuration = 1.3f; // vuelo al tablero
    public static float SortDuration(int rounds) => IntroTime + rounds * RoundTime + 0.3f + SortTime + HoldTime;

    private const float CardW = 300f, CardH = 420f, Gap = 70f, NameH = 52f, DiceSize = 96f;

    private static TurnOrderIntroUI s_active;

    private class Seat
    {
        public RectTransform root, card;
        public Image cardImg, dice;
        public TMP_Text name, ordinal, diceNum;
        public int lastValue;
    }

    private readonly List<Seat> _seats = new List<Seat>();
    private CanvasGroup _group;
    private RectTransform _canvasRt;
    private Canvas _canvas;
    private TMP_FontAsset _font;
    private Material _outline;
    private TMP_Text _title;
    private int[] _order;

    public static void Play(string[] names, int[] characters, int rounds, int[] rollsFlat, int[] order)
    {
        if (s_active != null) Destroy(s_active.gameObject);
        var go = new GameObject("TurnOrderIntroUI");
        s_active = go.AddComponent<TurnOrderIntroUI>();
        s_active.StartCoroutine(s_active.Run(names, characters, rounds, rollsFlat, order));
    }

    public static void FlyToBoard()
    {
        if (s_active != null) s_active.StartCoroutine(s_active.Fly());
    }

    private void OnDestroy() { if (s_active == this) s_active = null; DOTween.Kill(this); }

    // ---------------------------------------------------------------- Construcción

    private void Build(int n, string[] names, int[] characters)
    {
        _font = Resources.Load<TMP_FontAsset>("Fonts/boi SDF");
        _outline = Resources.Load<Material>("Fonts/boi SDF Outline");

        _canvas = gameObject.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay; // encima de todo (es solo un momento, al empezar)
        _canvas.sortingOrder = 500;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        gameObject.AddComponent<GraphicRaycaster>();
        _canvasRt = (RectTransform)transform;

        var bg = NewRect("Bg", _canvasRt, typeof(CanvasRenderer), typeof(Image));
        bg.anchorMin = Vector2.zero; bg.anchorMax = Vector2.one; bg.offsetMin = bg.offsetMax = Vector2.zero;
        bg.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.78f);
        _group = gameObject.AddComponent<CanvasGroup>();
        _group.alpha = 0f;

        _title = NewText(_canvasRt, "Orden de turnos", 64f);
        _title.rectTransform.anchorMin = _title.rectTransform.anchorMax = new Vector2(0.5f, 0.88f);
        _title.rectTransform.sizeDelta = new Vector2(1400f, 90f);

        var charUI = CharacterSelectionUI.Instance != null ? CharacterSelectionUI.Instance : FindFirstObjectByType<CharacterSelectionUI>(FindObjectsInactive.Include);
        for (int i = 0; i < n; i++)
        {
            var s = new Seat();
            s.root = NewRect("Seat" + i, _canvasRt);
            s.root.anchorMin = s.root.anchorMax = new Vector2(0.5f, 0.5f);
            s.root.sizeDelta = new Vector2(CardW, NameH + CardH + DiceSize + 30f);
            s.root.anchoredPosition = new Vector2(SlotX(i, n), -20f);

            s.name = NewText(s.root, i < names.Length ? names[i] : $"Jugador {i + 1}", 38f);
            s.name.rectTransform.anchorMin = s.name.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            s.name.rectTransform.sizeDelta = new Vector2(CardW + Gap, NameH);
            s.name.rectTransform.anchoredPosition = new Vector2(0f, -NameH * 0.5f);

            s.card = NewRect("Card", s.root, typeof(CanvasRenderer), typeof(Image));
            s.card.anchorMin = s.card.anchorMax = new Vector2(0.5f, 1f);
            s.card.pivot = new Vector2(0.5f, 1f);
            s.card.sizeDelta = new Vector2(CardW, CardH);
            s.card.anchoredPosition = new Vector2(0f, -NameH);
            s.cardImg = s.card.GetComponent<Image>();
            s.cardImg.preserveAspect = true;
            s.cardImg.raycastTarget = false;
            var so = charUI != null && i < characters.Length ? charUI.ResolveCharacterSO((CharacterType)characters[i]) : null;
            if (so == null && i < characters.Length)
                foreach (var c in Resources.FindObjectsOfTypeAll<CharacterDataSO>()) if (c != null && (int)c.characterType == characters[i]) { so = c; break; }
            if (so != null && so.characterCardFront != null) s.cardImg.sprite = so.characterCardFront;
            else s.cardImg.color = new Color(0.25f, 0.25f, 0.25f);

            // Puesto (1º, 2º...) en la esquina de la carta, aparece al ordenar
            s.ordinal = NewText(s.card, "", 64f);
            s.ordinal.rectTransform.anchorMin = s.ordinal.rectTransform.anchorMax = new Vector2(0f, 1f);
            s.ordinal.rectTransform.sizeDelta = new Vector2(120f, 90f);
            s.ordinal.rectTransform.anchoredPosition = new Vector2(30f, -10f);
            s.ordinal.color = new Color(1f, 0.84f, 0.25f, 0f);

            var diceRt = NewRect("Dice", s.root, typeof(CanvasRenderer), typeof(Image));
            diceRt.anchorMin = diceRt.anchorMax = new Vector2(0.5f, 0f);
            diceRt.pivot = new Vector2(0.5f, 0f);
            diceRt.sizeDelta = new Vector2(DiceSize, DiceSize);
            diceRt.anchoredPosition = new Vector2(0f, 6f);
            s.dice = diceRt.GetComponent<Image>();
            s.dice.preserveAspect = true;
            s.dice.raycastTarget = false;
            s.diceNum = NewText(diceRt, "", 56f); // por si no hay sprites de dado
            s.diceNum.rectTransform.anchorMin = Vector2.zero; s.diceNum.rectTransform.anchorMax = Vector2.one;
            s.diceNum.rectTransform.offsetMin = s.diceNum.rectTransform.offsetMax = Vector2.zero;
            s.diceNum.color = Color.black;
            SetDice(s, 1);
            s.dice.color = new Color(1f, 1f, 1f, 0f);

            s.root.localScale = Vector3.zero;
            _seats.Add(s);
        }
    }

    private static float SlotX(int i, int n)
    {
        float total = n * CardW + (n - 1) * Gap;
        return -total * 0.5f + CardW * 0.5f + i * (CardW + Gap);
    }

    private DiceRollerUI _diceUI;
    private void SetDice(Seat s, int value)
    {
        if (_diceUI == null) _diceUI = FindFirstObjectByType<DiceRollerUI>(FindObjectsInactive.Include);
        Sprite sp = null;
        try { sp = _diceUI != null ? _diceUI.GetFaceSprite(value) : null; } catch { sp = null; }
        s.dice.sprite = sp;
        s.diceNum.text = sp == null ? value.ToString() : "";
        if (sp == null) s.dice.color = new Color(1f, 1f, 1f, s.dice.color.a); // cuadro blanco con el número
        s.lastValue = value;
    }

    // ---------------------------------------------------------------- Animación

    private IEnumerator Run(string[] names, int[] characters, int rounds, int[] rollsFlat, int[] order)
    {
        int n = characters.Length;
        _order = order;
        Build(n, names, characters);
        _group.DOFade(1f, 0.4f).SetUpdate(true).SetTarget(this);
        for (int i = 0; i < n; i++)
        {
            var s = _seats[i];
            s.root.DOScale(1f, 0.35f).SetEase(Ease.OutBack).SetDelay(0.25f + i * 0.15f).SetUpdate(true).SetTarget(this);
            s.dice.DOFade(1f, 0.3f).SetDelay(0.5f + i * 0.15f).SetUpdate(true).SetTarget(this);
        }
        yield return new WaitForSecondsRealtime(IntroTime);

        for (int r = 0; r < rounds; r++)
        {
            var rolling = new List<int>();
            for (int i = 0; i < n; i++) if (r * n + i < rollsFlat.Length && rollsFlat[r * n + i] > 0) rolling.Add(i);
            if (r > 0) _title.text = "¡Empate! Vuelven a tirar";
            for (int i = 0; i < n; i++) _seats[i].dice.DOFade(rolling.Contains(i) ? 1f : 0.35f, 0.2f).SetUpdate(true).SetTarget(this);
            AudioManager.Play("dice_roll", 1f, 0.06f, 0.15f);

            // Giro continuo que se va frenando + saltitos; las caras cambian cada vez más lento (antes la rotación saltaba
            // a ángulos al azar cada 70 ms y se veía entrecortado)
            if (_diceUI == null) _diceUI = FindFirstObjectByType<DiceRollerUI>(FindObjectsInactive.Include); // buscarlo antes, no en el primer cuadro del giro
            float t = 0f;
            const float spin = 1.0f;
            float next = 0f;
            var basePos = new Dictionary<int, Vector2>();
            var angle = new Dictionary<int, float>();
            var dir = new Dictionary<int, float>();
            foreach (var i in rolling)
            {
                basePos[i] = _seats[i].dice.rectTransform.anchoredPosition;
                angle[i] = 0f;
                dir[i] = Random.value < 0.5f ? -1f : 1f;
            }
            while (t < spin)
            {
                float k = Mathf.Clamp01(t / spin);
                float speed = Mathf.Lerp(1080f, 60f, k * k); // grados por segundo
                float hop = Mathf.Abs(Mathf.Sin(t * Mathf.PI * 4f)) * 22f * (1f - k); // saltos que se apagan
                bool swap = t >= next;
                foreach (var i in rolling)
                {
                    var rt = _seats[i].dice.rectTransform;
                    if (swap) SetDice(_seats[i], Random.Range(1, 7));
                    angle[i] += dir[i] * speed * Time.unscaledDeltaTime;
                    rt.localRotation = Quaternion.Euler(0f, 0f, angle[i]);
                    rt.anchoredPosition = basePos[i] + new Vector2(0f, hop);
                }
                if (swap) next = t + Mathf.Lerp(0.05f, 0.16f, k); // se va frenando
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            foreach (var i in rolling)
            {
                SetDice(_seats[i], rollsFlat[r * n + i]);
                var rt = _seats[i].dice.rectTransform;
                rt.anchoredPosition = basePos[i];
                float a = Mathf.DeltaAngle(0f, angle[i]);
                rt.localRotation = Quaternion.Euler(0f, 0f, a);
                rt.DOLocalRotate(Vector3.zero, 0.2f).SetEase(Ease.OutBack).SetUpdate(true).SetTarget(this); // se endereza suave
                rt.localScale = Vector3.one * 1.3f;
                rt.DOScale(1f, 0.25f).SetEase(Ease.OutBack).SetUpdate(true).SetTarget(this);
            }
            AudioManager.Play("dice_land", 1f, 0.03f, 0.1f);
            yield return new WaitForSecondsRealtime(RoundTime - spin);
        }
        yield return new WaitForSecondsRealtime(0.3f);

        // Ordenar de izquierda a derecha: 1º, 2º...
        _title.text = "Orden de turnos";
        for (int k = 0; k < order.Length && k < n; k++)
        {
            var s = _seats[order[k]];
            s.root.DOAnchorPosX(SlotX(k, n), SortTime).SetEase(Ease.InOutCubic).SetUpdate(true).SetTarget(this);
            s.ordinal.text = (k + 1) + "º";
            s.ordinal.DOFade(1f, 0.3f).SetDelay(SortTime * 0.6f).SetUpdate(true).SetTarget(this);
            s.dice.DOFade(1f, 0.2f).SetUpdate(true).SetTarget(this);
        }
        AudioManager.Play("paper_out", 0.8f, 0.05f, 0.1f);
        yield return new WaitForSecondsRealtime(SortTime + HoldTime);
    }

    /// <summary>Cada carta vuela a la carta de personaje de su jugador en el tablero (los asientos ya están en orden: el
    /// k-ésimo del orden es el jugador k) y la pantalla se desvanece.</summary>
    private IEnumerator Fly()
    {
        yield return null; // el tablero se acaba de armar: un cuadro para que se acomode
        var board = FindFirstObjectByType<BoardUIManager>();
        var cam = Camera.main;
        int n = _seats.Count;
        _title.DOFade(0f, 0.3f).SetUpdate(true).SetTarget(this);
        for (int k = 0; k < n && _order != null && k < _order.Length; k++)
        {
            var s = _seats[_order[k]];
            s.name.DOFade(0f, 0.25f).SetUpdate(true).SetTarget(this);
            s.ordinal.DOFade(0f, 0.25f).SetUpdate(true).SetTarget(this);
            s.dice.DOFade(0f, 0.25f).SetUpdate(true).SetTarget(this);
            s.diceNum.DOFade(0f, 0.25f).SetUpdate(true).SetTarget(this);

            var pk = GameManager.Instance != null ? GameManager.Instance.GetPlayer(k) : null;
            var disp = board != null && pk != null ? board.GetDisplay(pk.playerId) : null;
            var sr = disp != null ? disp.characterCardRenderer : null;
            if (sr == null || cam == null)
            {
                s.cardImg.DOFade(0f, 0.6f).SetDelay(0.2f).SetUpdate(true).SetTarget(this);
                continue;
            }
            var b = sr.bounds;
            Vector2 sMin = cam.WorldToScreenPoint(b.min), sMax = cam.WorldToScreenPoint(b.max), sCenter = cam.WorldToScreenPoint(b.center);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRt, sCenter, null, out var target);
            float scale = _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
            float targetH = Mathf.Abs(sMax.y - sMin.y) / scale;
            float k2 = Mathf.Clamp(targetH / CardH, 0.05f, 2f);

            // La carta sale de su asiento hacia el centro de la carta del tablero
            var cardRt = s.card;
            Vector3 centerWorld = cardRt.TransformPoint(cardRt.rect.center);
            cardRt.SetParent(_canvasRt, false);
            cardRt.anchorMin = cardRt.anchorMax = cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(CardW, CardH);
            cardRt.localScale = Vector3.one;
            cardRt.position = centerWorld; // mismo lugar, ahora con el pivote al centro
            float delay = 0.1f + k * 0.08f;
            cardRt.DOAnchorPos(target, 0.75f).SetEase(Ease.InOutCubic).SetDelay(delay).SetUpdate(true).SetTarget(this);
            cardRt.DOScale(k2, 0.75f).SetEase(Ease.InOutCubic).SetDelay(delay).SetUpdate(true).SetTarget(this);
            s.cardImg.DOFade(0f, 0.25f).SetDelay(delay + 0.75f).SetUpdate(true).SetTarget(this);
        }
        var bg = _canvasRt.Find("Bg");
        if (bg != null) bg.GetComponent<Image>().DOFade(0f, 0.6f).SetDelay(0.35f).SetUpdate(true).SetTarget(this);
        yield return new WaitForSecondsRealtime(PlaceDuration);
        Destroy(gameObject);
    }

    // ---------------------------------------------------------------- Utilidades

    private TextMeshProUGUI NewText(Transform parent, string text, float size)
    {
        var rt = NewRect("Text", parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (_font != null) t.font = _font;
        if (_outline != null) t.fontSharedMaterial = _outline;
        t.text = text;
        t.fontSize = size;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        return t;
    }

    private static RectTransform NewRect(string name, Transform parent, params System.Type[] components)
    {
        var types = new System.Type[components.Length + 1];
        types[0] = typeof(RectTransform);
        System.Array.Copy(components, 0, types, 1, components.Length);
        var go = new GameObject(name, types);
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        return rt;
    }
}
