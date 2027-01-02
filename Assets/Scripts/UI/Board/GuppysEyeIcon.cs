using UnityEngine;

/// <summary>
/// Guppy's Eye: ojo (el mismo de There's Options) encima de la carta de personaje de cada OTRO jugador,
/// cuya mano está revelada (la de todos menos el dueño del objeto), en la pantalla de cualquier otro jugador. Al pulsarlo muestra esa mano en un panel.
/// No avisa a nadie (ni chat ni mensajes) y no entra en la cadena.
/// </summary>
public class GuppysEyeIcon : MonoBehaviour
{
    private const float IconFraction = 0.30f; // alto del ojo respecto del alto de la carta de personaje
    private PlayerBoardDisplay _board;
    private SpriteRenderer _card;
    private SpriteRenderer _sr;
    private bool _shown;
    private float _pressAt = -10f;
    private const float PressDuration = 0.22f;

    public static void Attach(PlayerBoardDisplay board, SpriteRenderer characterCard)
    {
        if (board == null || characterCard == null || board.transform.Find("GuppysEye") != null) return;
        var go = new GameObject("GuppysEye");
        go.transform.SetParent(board.transform, false); // no en la carta: la carta gira 90° al usar la habilidad
        var eye = go.AddComponent<GuppysEyeIcon>();
        eye._board = board;
        eye._card = characterCard;
    }

    private void Awake()
    {
        _sr = gameObject.AddComponent<SpriteRenderer>();
        _sr.sprite = Resources.Load<Sprite>("Elementos/icon_eye");
        SetShown(false);
    }

    private void LateUpdate()
    {
        var gm = GameManager.Instance;
        var target = _board != null ? _board.BoundPlayerForSouls : null;
        var me = gm != null ? LocalPlayer(gm) : null;
        bool show = gm != null && _card != null && _card.enabled && _sr.sprite != null && target != null && me != null && me != target
                    && gm.HandRevealedByGuppysEye(target) && !gm.IsGameOver && !CardPreviewUI.BoardInputLocked;
        if (show != _shown) SetShown(show);
        if (!show) return;

        var b = _card.bounds;
        float size = Mathf.Max(0.2f, Mathf.Min(b.size.x, b.size.y) * IconFraction);
        transform.position = new Vector3(b.center.x, b.center.y, _card.transform.position.z - 0.1f);
        transform.rotation = Quaternion.identity;
        var ps = transform.parent != null ? transform.parent.lossyScale : Vector3.one;
        float s = size / Mathf.Max(0.0001f, _sr.sprite.bounds.size.y);
        float pt = (Time.unscaledTime - _pressAt) / PressDuration;
        bool pressing = pt >= 0f && pt < 1f;
        if (pressing) s *= 1f - 0.22f * Mathf.Sin(pt * Mathf.PI);
        transform.localScale = new Vector3(s / Mathf.Max(0.0001f, Mathf.Abs(ps.x)), s / Mathf.Max(0.0001f, Mathf.Abs(ps.y)), 1f);
        _sr.sortingLayerID = _card.sortingLayerID;
        _sr.sortingOrder = _card.sortingOrder + 6;
        bool hover = MouseOver();
        _sr.color = pressing ? new Color(0.7f, 0.7f, 0.6f) : hover ? new Color(1f, 1f, 0.75f) : Color.white;
    }

    private bool MouseOver()
    {
        if (!_shown || _sr == null || Camera.main == null) return false;
        var wp = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        var c = _sr.bounds.center;
        float r = _sr.bounds.extents.y;
        return (new Vector2(wp.x - c.x, wp.y - c.y)).sqrMagnitude <= r * r;
    }

    private static readonly System.Collections.Generic.List<GuppysEyeIcon> _all = new System.Collections.Generic.List<GuppysEyeIcon>();
    private void OnEnable() { if (!_all.Contains(this)) _all.Add(this); }
    private void OnDisable() { _all.Remove(this); }

    /// <summary>Clic sobre la carta de personaje de 'owner': si cae en su ojo, muestra la mano y se consume el clic (sin vista previa).</summary>
    public static bool HandleCharacterClick(PlayerData owner)
    {
        if (owner == null) return false;
        foreach (var eye in _all)
        {
            if (eye == null || eye._board == null || eye._board.BoundPlayerForSouls != owner || !eye.MouseOver()) continue;
            eye.Peek();
            return true;
        }
        return false;
    }

    private void Update()
    {
        // Clic propio (el ojo no tiene collider): se comprueba por distancia al centro
        if (!_shown || !Input.GetMouseButtonDown(0)) return;
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) return;
        if (PanelMinimizeUtil.IsPointerOverBlockingPanel()) return;
        if (MouseOver()) Peek();
    }

    private void Peek()
    {
        if (!_shown || CardPreviewUI.IsPreviewSuppressed()) return;
        if (Time.unscaledTime - _pressAt < PressDuration) return; // evita doble apertura en el mismo clic
        _pressAt = Time.unscaledTime;
        var gm = GameManager.Instance;
        var target = _board != null ? _board.BoundPlayerForSouls : null;
        if (gm == null || target == null) return;
        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            var bridge = NetworkGameBridge.Instance;
            if (bridge != null) bridge.RequestGuppysEyeServerRpc(gm.GetAllPlayers().IndexOf(target));
        }
        else
        {
            var hand = gm.GuppysEyeHand(LocalPlayer(gm), target);
            if (hand != null) gm.ShowGuppysEyeHandLocal(target, hand);
        }
    }

    private static PlayerData LocalPlayer(GameManager gm)
    {
        var bridge = NetworkGameBridge.Instance;
        return bridge != null && bridge.LocalPlayerIndex >= 0 ? gm.GetPlayer(bridge.LocalPlayerIndex) : gm.GetCurrentPlayer();
    }

    private void SetShown(bool on)
    {
        _shown = on;
        if (_sr != null) _sr.enabled = on;
    }
}
