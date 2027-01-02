using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using UnityEngine;
using Unity.Netcode;

/// <summary>
/// Almas globales (Bonus Souls): al empezar la partida se sortean 3 del pool (Resources/BonusSouls). El primer jugador que cumpla
/// la meta de una (25¢, 10 cartas de Loot en la mano, 2 objetos de Guppy...) la gana: cuenta como 1 alma.
/// El servidor (u offline) sortea y decide quién la gana; los clientes reciben las cartas sorteadas y los ganadores por red.
/// </summary>
public partial class GameManager
{
    public const int BonusSoulsPerGame = 3;

    private readonly List<CardData> _bonusSouls = new List<CardData>();
    private readonly List<int> _bonusSoulWinner = new List<int>(); // playerId del ganador, -1 = disponible
    private int[] _pendingBonusSoulIds;                             // cliente: las que sorteó el servidor
    private bool _bonusSoulAwarding;
    private Coroutine _bonusSoulWatch;

    /// <summary>true mientras se ve la presentación de las almas globales al empezar: nadie puede actuar y aún no se reparte.</summary>
    public bool SetupIntroRunning { get; private set; }
    /// <summary>El botón de almas globales se muestra recién cuando las cartas de la presentación llegan a él.</summary>
    public bool BonusSoulsButtonReady { get; private set; }

    public event Action OnBonusSoulsChanged;
    /// <summary>Servidor: un jugador ganó el alma global de ese índice (el bridge lo replica).</summary>
    public event Action<int, PlayerData> OnBonusSoulWon;

    public int BonusSoulCount => _bonusSouls.Count;
    public CardData GetBonusSoul(int i) => i >= 0 && i < _bonusSouls.Count ? _bonusSouls[i] : null;
    public PlayerData GetBonusSoulWinner(int i) => i >= 0 && i < _bonusSoulWinner.Count && _bonusSoulWinner[i] >= 0 ? GetPlayer(_bonusSoulWinner[i]) : null;
    public int BonusSoulsAvailable => _bonusSoulWinner.Count(w => w < 0);

    private static List<CardDataSO> LoadBonusSoulPool()
    {
        return Resources.LoadAll<CardDataSO>("BonusSouls")
            .Where(so => so != null && so.bonusSoulCondition != BonusSoulCondition.None)
            .GroupBy(so => so.cardId).Select(g => g.First())
            .OrderBy(so => so.cardId).ToList();
    }

    internal static void AddBonusSoulsToRegistry(Dictionary<int, CardDataSO> registry)
    {
        foreach (var so in LoadBonusSoulPool()) if (!registry.ContainsKey(so.cardId)) registry[so.cardId] = so;
    }

    /// <summary>Cliente: ids de las almas globales que sorteó el servidor (antes de ContinueGameSetup).</summary>
    internal void SetPendingBonusSoulIds(int[] ids) { _pendingBonusSoulIds = ids; }

    internal int[] GetBonusSoulIds() => _bonusSouls.Select(c => c.cardId).ToArray();

    /// <summary>Servidor/offline: sortea 3 del pool. Cliente: usa las que mandó el servidor.</summary>
    private void PrepareBonusSouls()
    {
        _bonusSouls.Clear();
        _bonusSoulWinner.Clear();
        BonusSoulsButtonReady = false;
        var pool = LoadBonusSoulPool();
        List<CardDataSO> chosen;
        if (_pendingBonusSoulIds != null)
        {
            chosen = new List<CardDataSO>();
            foreach (var id in _pendingBonusSoulIds) { var so = pool.Find(p => p.cardId == id); if (so != null) chosen.Add(so); }
        }
        else
        {
            chosen = new List<CardDataSO>(pool);
            for (int i = chosen.Count - 1; i > 0; i--) { int j = UnityEngine.Random.Range(0, i + 1); (chosen[i], chosen[j]) = (chosen[j], chosen[i]); }
            if (chosen.Count > BonusSoulsPerGame) chosen.RemoveRange(BonusSoulsPerGame, chosen.Count - BonusSoulsPerGame);
        }
        foreach (var so in chosen) { _bonusSouls.Add(so.ToCardData()); _bonusSoulWinner.Add(-1); }
        OnBonusSoulsChanged?.Invoke();
    }

    /// <summary>
    /// Presentación al empezar: las almas globales salen boca abajo en el centro, tiemblan, brillan y se revelan; luego vuelan al botón.
    /// Recién al terminar se reparten las cartas iniciales y empieza el primer turno (finish).
    /// </summary>
    private IEnumerator BonusSoulsIntroThenFinish(Action finish)
    {
        SetupIntroRunning = true;
        s_treasureRevealCount++;
        try { yield return BonusSoulsIntroInner(); }
        finally
        {
            s_treasureRevealCount = Mathf.Max(0, s_treasureRevealCount - 1);
            BonusSoulsButtonReady = true;
            OnBonusSoulsChanged?.Invoke();
        }
        // En red el servidor termina un poco DESPUÉS que los clientes (que recibieron el setup con algo de latencia): cada uno reparte
        // por su cuenta y el servidor recién empieza a replicar la partida cuando todos ya repartieron.
        if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer && NetworkManager.Singleton.ConnectedClientsIds.Count > 1)
            yield return new WaitForSeconds(0.75f);
        try { finish?.Invoke(); }
        finally { SetupIntroRunning = false; }
        StartBonusSoulWatch();
    }

    private static int TopSortingLayerId()
    {
        var layers = SortingLayer.layers;
        return layers != null && layers.Length > 0 ? layers[layers.Length - 1].id : 0;
    }

    private static SpriteRenderer CreateDim(Camera cam, Vector3 center, int layer)
    {
        var dimGO = new GameObject("Dim");
        dimGO.transform.position = new Vector3(center.x, center.y, 0f);
        var dim = dimGO.AddComponent<SpriteRenderer>();
        dim.sprite = PlainWhiteSprite();
        dim.sortingLayerID = layer;
        dim.sortingOrder = 2990;
        dim.color = new Color(0f, 0f, 0f, 0f);
        float viewH = cam.orthographic ? cam.orthographicSize * 2f : 20f;
        dimGO.transform.localScale = new Vector3(viewH * cam.aspect * 1.2f, viewH * 1.2f, 1f);
        return dim;
    }

    private class RevealCard
    {
        public GameObject root;
        public SpriteRenderer card, glow, white;
        public ParticleSystem sparks;
        public Vector2 size;
        public Vector3 glowBase;
        public float frontScale;
        public Sprite front;
    }

    private static RevealCard CreateRevealCard(Sprite back, Sprite front, float targetH, Vector3 pos, int layer, Color glowColor)
    {
        float ScaleFor(Sprite sp) => sp != null && sp.bounds.size.y > 0.001f ? targetH / sp.bounds.size.y : 1f;
        var rc = new RevealCard { front = front, frontScale = ScaleFor(front) };
        Sprite shown = back != null ? back : front;
        float scale = ScaleFor(shown);
        rc.size = shown != null ? (Vector2)shown.bounds.size * scale : new Vector2(targetH * 0.72f, targetH);
        rc.root = new GameObject("BonusSoulRevealCard");
        rc.root.transform.position = pos;

        rc.glow = RevealFx.CreateGlow(rc.root.transform, rc.size, glowColor, 2998); // resplandor suave, sin bordes
        rc.glowBase = rc.glow.transform.localScale;

        var cardGO = new GameObject("Card");
        cardGO.transform.SetParent(rc.root.transform, false);
        rc.card = cardGO.AddComponent<SpriteRenderer>();
        rc.card.sprite = shown;
        rc.card.sortingOrder = 3000;
        cardGO.transform.localScale = Vector3.one * scale;

        rc.white = RevealFx.CreateWhiteOut(rc.root.transform, shown, scale, rc.size, 3001); // silueta exacta de la carta

        rc.sparks = CreateRevealSparks(rc.root.transform, rc.size);
        foreach (var r in rc.root.GetComponentsInChildren<Renderer>(true)) r.sortingLayerID = layer;
        HolyMotesFx.Attach(rc.card); // almas: motas de luz blancas, como los monstruos benditos
        return rc;
    }

    private IEnumerator BonusSoulsIntroInner()
    {
        var cam = Camera.main;
        if (cam == null || _bonusSouls.Count == 0) yield break;
        if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.HidePreview(); // la mesa no se puede mirar durante la presentación
        BonusSoulsUI.Ensure();

        int n = _bonusSouls.Count;
        int layer = TopSortingLayerId();
        Vector3 center = cam.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 10f));
        center.z = 0f;
        float viewH = cam.orthographic ? cam.orthographicSize * 2f : 10f;
        float viewW = viewH * cam.aspect;
        float targetH = Mathf.Min(viewH * 0.5f, (viewW * 0.8f / n) / 0.72f);
        float gap = targetH * 0.72f + targetH * 0.12f;
        Sprite back = Resources.Load<Sprite>("Cards/Back/Bonus_Soul_Back");

        var dim = CreateDim(cam, center, layer);
        dim.DOFade(0.7f, 0.35f);
        yield return new WaitForSeconds(0.3f);

        var cards = new List<RevealCard>();
        for (int i = 0; i < n; i++)
        {
            var c = _bonusSouls[i];
            Sprite front = c.frontSprite;
            if (front == null && !string.IsNullOrEmpty(c.frontSpritePath)) front = Resources.Load<Sprite>(c.frontSpritePath);
            if (front == null) front = back;
            Vector3 pos = center + Vector3.right * gap * (i - (n - 1) * 0.5f);
            var rc = CreateRevealCard(back, front, targetH, pos, layer, new Color(0.75f, 0.9f, 1f));
            rc.root.transform.localScale = Vector3.zero;
            cards.Add(rc);
            // 1) Aparecen de una en una
            rc.root.transform.DOScale(1f, 0.35f).SetEase(Ease.OutBack);
            yield return new WaitForSeconds(0.25f);
        }
        yield return new WaitForSeconds(0.45f);

        // 2) Tiemblan, brillan y se vuelven blancas (todas a la vez). Sonido: el comienzo de "power up 4" como subida de tensión
        const float charge = 1.4f;
        var buildup = AudioManager.PlayHandle("power up 4");
        foreach (var rc in cards)
        {
            var sp = rc.sparks;
            float rate = 6f;
            var e = sp.emission; e.rateOverTime = rate;
            DOTween.To(() => rate, v => { rate = v; if (sp != null) { var e2 = sp.emission; e2.rateOverTime = v; } }, 60f, charge).SetEase(Ease.InQuad);
            rc.glow.DOFade(0.85f, charge).SetEase(Ease.InQuad);
            rc.glow.transform.DOScale(rc.glowBase * 1.2f, charge).SetEase(Ease.InQuad);
            rc.white.DOFade(0.95f, charge).SetEase(Ease.InQuad);
            AcceleratingTremble(rc.root.transform, charge, rc.size.x * 0.035f, 7f); // temblor que empieza lento y se acelera
        }
        yield return new WaitForSeconds(charge);
        AudioManager.StopHandle(buildup, 0.12f); // solo la parte que dura la carga

        // 3) Se revelan de una en una (estallido de chispas). "superholy" en cada una, mismo tono
        for (int ci = 0; ci < cards.Count; ci++)
        {
            var rc = cards[ci];
            AudioManager.PlayPitched("superholy", 1f, 0.85f);
            rc.root.transform.localRotation = Quaternion.identity;
            yield return rc.root.transform.DOScaleX(0f, 0.12f).SetEase(Ease.InQuad).WaitForCompletion();
            rc.card.sprite = rc.front;
            rc.card.transform.localScale = Vector3.one * rc.frontScale;
            Vector2 fs = rc.front != null ? (Vector2)rc.front.bounds.size * rc.frontScale : rc.size;
            RevealFx.SetWhiteOutSprite(rc.white, rc.front, rc.frontScale, fs);
            var e = rc.sparks.emission; e.rateOverTime = 0f;
            rc.sparks.Emit(60);
            yield return rc.root.transform.DOScaleX(1f, 0.12f).SetEase(Ease.OutQuad).WaitForCompletion();
            rc.white.DOFade(0f, 0.45f);
            rc.glow.transform.DOKill();
            rc.glow.transform.localScale = rc.glowBase;
            rc.glow.DOFade(0.6f, 0.6f); // queda brillando detrás, latiendo
            RevealFx.Pulse(rc.glow);
            rc.root.transform.DOPunchScale(Vector3.one * 0.08f, 0.3f, 6, 0.6f);
            rc.root.transform.DOShakePosition(0.35f, new Vector3(rc.size.x * 0.03f, rc.size.y * 0.02f, 0f), 28, 90f, false, true); // pequeño temblor al revelarse
            yield return new WaitForSeconds(0.3f);
        }
        yield return new WaitForSeconds(2.6f); // se leen las metas

        // 4) Vuelan al botón de almas globales, achicándose; el fondo se aclara y aparece el tablero
        BoardCover.Reveal(0.6f);
        BonusSoulsButtonReady = true;
        OnBonusSoulsChanged?.Invoke();
        yield return null;
        Vector3 target = center;
        if (BonusSoulsUI.Instance != null && BonusSoulsUI.Instance.TryGetButtonWorldPosition(cam, out var bp)) target = bp;
        dim.DOFade(0f, 0.6f);
        foreach (var rc in cards) { rc.glow.DOKill(); rc.glow.DOFade(0f, 0.4f); }
        Sequence last = null;
        for (int i = 0; i < cards.Count; i++)
        {
            var t = cards[i].root.transform;
            var seq = DOTween.Sequence();
            seq.AppendInterval(i * 0.12f);
            seq.Append(t.DOMove(target, 0.6f).SetEase(Ease.InQuad));
            seq.Join(t.DOScale(0.08f, 0.6f).SetEase(Ease.InQuad));
            last = seq;
        }
        if (last != null) yield return last.WaitForCompletion();
        foreach (var rc in cards) if (rc.root != null) Destroy(rc.root);
        Destroy(dim.gameObject);
        BonusSoulsUI.Instance?.PunchButton();
    }

    // ---------------- Ganar un alma global ----------------

    private void StartBonusSoulWatch()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || _bonusSouls.Count == 0) return;
        if (_bonusSoulWatch != null) StopCoroutine(_bonusSoulWatch);
        _bonusSoulWatch = StartCoroutine(BonusSoulWatchRoutine());
    }

    /// <summary>Servidor/offline: revisa las metas varias veces por segundo; el primero que cumpla una (en orden de turno) la gana.</summary>
    private IEnumerator BonusSoulWatchRoutine()
    {
        var wait = new WaitForSeconds(0.2f);
        while (true)
        {
            yield return wait;
            // No mientras se ve otra animación grande (revelado de un tesoro comprado...): el alma sale recién al terminar
            if (_bonusSoulAwarding || SetupIntroRunning || players == null || s_treasureRevealCount > 0) continue;
            if (SoulGainBlocked) continue; // All Hallows' Eve: las almas globales esperan a que cambie la habitación
            if (players.Exists(p => p != null && p.souls >= soulsToWin)) yield break; // la partida terminó
            for (int i = 0; i < _bonusSouls.Count; i++)
            {
                if (_bonusSoulWinner[i] >= 0 || !BonusSoulReady(i)) continue;
                var soul = _bonusSouls[i];
                if (IsCounterBonusSoul(soul))
                {
                    // 6º contador: la gana el jugador activo
                    var active = GetCurrentPlayer();
                    if (active == null) continue;
                    StartCoroutine(AwardBonusSoulRoutine(i, active));
                    break;
                }
                if (IsPickBonusSoul(soul))
                {
                    if (IsCardDecisionOpen || Chain.IsRunning || Chain.IsResolving) continue; // elige cuando no hay otra elección en curso
                    StartCoroutine(AwardBonusSoulByPickRoutine(i));
                    break;
                }
                var winner = PlayersInTurnOrder().FirstOrDefault(p => p != null && MeetsBonusSoul(p, soul));
                if (winner == null) continue;
                StartCoroutine(AwardBonusSoulRoutine(i, winner));
                break; // una a la vez
            }
        }
    }

    private static bool MeetsBonusSoul(PlayerData p, CardData soul)
    {
        int n = soul.bonusSoulThreshold;
        switch (soul.bonusSoulCondition)
        {
            case BonusSoulCondition.SoulsPickFewest: return p.souls >= n;
            case BonusSoulCondition.ItemsPickFewest: return OwnedItems(p).Count() >= n;
            case BonusSoulCondition.Coins: return p.coins >= n;
            case BonusSoulCondition.LootInHand: return p.hand != null && p.hand.Count >= n;
            case BonusSoulCondition.GuppyItems:
                int g = 0;
                foreach (var it in p.passiveItems) if (it != null && it.isGuppy) g++;
                foreach (var it in p.activeItems) if (it != null && it.isGuppy) g++;
                return g >= n;
            default: return false;
        }
    }

    internal const int KindBonusSoulPlayer = 101; // Soul of Envy / Sloth: el jugador activo elige quién gana el alma (tablero)
    private string _bonusSoulPickName;
    /// <summary>Nombre del alma que se está eligiendo (el cliente no recibe el nombre: usa la primera alma de elegir aún sin dueño que ya se cumple).</summary>
    public string BonusSoulPickName
    {
        get
        {
            if (!NetworkPrototypeHelper.IsRemoteClient && !string.IsNullOrEmpty(_bonusSoulPickName)) return _bonusSoulPickName;
            for (int i = 0; i < _bonusSouls.Count && i < _bonusSoulWinner.Count; i++)
                if (_bonusSoulWinner[i] < 0 && IsPickBonusSoul(_bonusSouls[i]) && BonusSoulReady(i)) return _bonusSouls[i].cardName;
            for (int i = 0; i < _bonusSouls.Count && i < _bonusSoulWinner.Count; i++)
                if (_bonusSoulWinner[i] < 0 && IsPickBonusSoul(_bonusSouls[i])) return _bonusSouls[i].cardName;
            return "Alma global";
        }
    }

    private static bool IsCounterBonusSoul(CardData s) => s != null && (s.bonusSoulCondition == BonusSoulCondition.TreasureCounters
        || s.bonusSoulCondition == BonusSoulCondition.KillCounters || s.bonusSoulCondition == BonusSoulCondition.DeathCounters);
    private static bool IsPickBonusSoul(CardData s) => s != null && (s.bonusSoulCondition == BonusSoulCondition.SoulsPickFewest
        || s.bonusSoulCondition == BonusSoulCondition.ItemsPickFewest);
    /// <summary>¿El alma global lleva contadores? (el menú de almas los muestra)</summary>
    public static bool BonusSoulUsesCounters(CardData s) => IsCounterBonusSoul(s);

    /// <summary>¿El alma global 'i' (aún sin dueño) ya cumplió su condición?</summary>
    private bool BonusSoulReady(int i)
    {
        if (i < 0 || i >= _bonusSouls.Count || players == null) return false;
        var soul = _bonusSouls[i];
        if (IsCounterBonusSoul(soul)) return soul.counters >= Mathf.Max(1, soul.bonusSoulThreshold);
        return players.Exists(pl => pl != null && MeetsBonusSoul(pl, soul));
    }

    /// <summary>Todos los procesos: cambió la cantidad de contadores del alma global de ese índice (el menú pone su punto verde).</summary>
    public event Action<int, int> OnBonusSoulCounterChanged;

    /// <summary>Servidor/offline: pasó un suceso que suma contadores (tesoro ganado, monstruo muerto, jugador muerto).</summary>
    internal void AddBonusSoulCounter(BonusSoulCondition condition)
    {
        if (NetworkPrototypeHelper.IsRemoteClient) return;
        for (int i = 0; i < _bonusSouls.Count && i < _bonusSoulWinner.Count; i++)
        {
            var soul = _bonusSouls[i];
            if (_bonusSoulWinner[i] >= 0 || soul == null || soul.bonusSoulCondition != condition) continue;
            int cap = Mathf.Max(1, soul.bonusSoulThreshold);
            if (soul.counters >= cap) continue;
            soul.counters++;
            OnBonusSoulCounterChanged?.Invoke(i, soul.counters);
            OnBonusSoulsChanged?.Invoke();
        }
    }

    /// <summary>Cliente: el servidor cambió los contadores de un alma global.</summary>
    internal void Network_MirrorBonusSoulCounter(int index, int value)
    {
        if (index < 0 || index >= _bonusSouls.Count || _bonusSouls[index] == null) return;
        if (_bonusSouls[index].counters == value) return;
        _bonusSouls[index].counters = value;
        OnBonusSoulCounterChanged?.Invoke(index, value);
        OnBonusSoulsChanged?.Invoke();
    }

    /// <summary>Soul of Envy / Sloth: el jugador activo elige entre los que tienen menos almas / objetos (si hay uno solo, va directo).</summary>
    private IEnumerator AwardBonusSoulByPickRoutine(int index)
    {
        _bonusSoulAwarding = true;
        PlayerData winner = null;
        try
        {
            var soul = _bonusSouls[index];
            bool bySouls = soul.bonusSoulCondition == BonusSoulCondition.SoulsPickFewest;
            var all = players.Where(pl => pl != null).ToList();
            int Value(PlayerData pl) => bySouls ? pl.souls : OwnedItems(pl).Count();
            int min = all.Min(Value);
            var options = all.Where(pl => Value(pl) == min).ToList();
            var active = GetCurrentPlayer() ?? options[0];
            if (options.Count == 1) winner = options[0];
            else
            {
                int picked = -2;
                _bonusSoulPickName = soul.cardName;
                BeginPlayerPick(active, options, i => picked = i, KindBonusSoulPlayer);
                while (picked == -2) yield return null;
                winner = picked >= 0 && picked < options.Count ? options[picked] : options[UnityEngine.Random.Range(0, options.Count)];
            }
        }
        finally { _bonusSoulAwarding = false; }
        if (winner != null) yield return AwardBonusSoulRoutine(index, winner);
    }

    private IEnumerator AwardBonusSoulRoutine(int index, PlayerData p)
    {
        _bonusSoulAwarding = true;
        try
        {
            _bonusSoulWinner[index] = p.playerId;
            var card = _bonusSouls[index];
            OnBonusSoulWon?.Invoke(index, p); // clientes: marcan al ganador y ven la misma animación
            OnBonusSoulsChanged?.Invoke();
            AddSouls(p, 1, card);
            yield return BonusSoulWonAnimation(card, p);
            if (p.souls >= soulsToWin) DeclareWinner(p);
        }
        finally { _bonusSoulAwarding = false; }
    }

    /// <summary>Cliente: el servidor dio el alma global 'index' a 'p' (el alma en sí llega por el mirror de almas).</summary>
    internal void Network_MirrorBonusSoulWon(int index, PlayerData p)
    {
        if (p == null || index < 0 || index >= _bonusSouls.Count) return;
        _bonusSoulWinner[index] = p.playerId;
        OnBonusSoulsChanged?.Invoke();
        StartCoroutine(BonusSoulWonAnimation(_bonusSouls[index], p));
    }

    /// <summary>El alma ganada aparece grande en el centro con un destello y vuela al contador de almas del ganador. La ven todos.</summary>
    private IEnumerator BonusSoulWonAnimation(CardData card, PlayerData p)
    {
        // Espera a que termine cualquier otra animación grande (revelado de tesoro, otra alma) antes de mostrarse
        while (s_treasureRevealCount > 0) yield return null;
        var cam = Camera.main;
        if (cam == null || card == null) yield break;
        s_treasureRevealCount++;
        if (CardPreviewUI.Instance != null) CardPreviewUI.Instance.HidePreview();
        GameObject root = null; SpriteRenderer dim = null;
        try
        {
            int layer = TopSortingLayerId();
            Vector3 center = cam.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 10f));
            center.z = 0f;
            float targetH = cam.orthographic ? cam.orthographicSize * 2f * 0.5f : 5f;
            Sprite front = card.frontSprite;
            if (front == null && !string.IsNullOrEmpty(card.frontSpritePath)) front = Resources.Load<Sprite>(card.frontSpritePath);

            dim = CreateDim(cam, center, layer);
            dim.DOFade(0.6f, 0.3f);
            var rc = CreateRevealCard(front, front, targetH, center, layer, new Color(0.75f, 0.9f, 1f));
            root = rc.root;
            root.transform.localScale = Vector3.zero;
            yield return root.transform.DOScale(1f, 0.4f).SetEase(Ease.OutBack).WaitForCompletion();
            rc.glow.color = new Color(rc.glow.color.r, rc.glow.color.g, rc.glow.color.b, 0.8f);
            rc.glow.DOFade(0.6f, 1.2f);
            RevealFx.Pulse(rc.glow); // brilla detrás, latiendo, como la carta del ganador
            rc.sparks.Emit(70);
            root.transform.DOPunchScale(Vector3.one * 0.08f, 0.3f, 6, 0.6f);
            root.transform.DOShakePosition(0.4f, new Vector3(rc.size.x * 0.03f, rc.size.y * 0.02f, 0f), 28, 90f, false, true); // pequeño temblor
            yield return new WaitForSeconds(1.8f);

            Vector3 target = center;
            if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out var board) && board != null)
                target = board.soulsIconRenderer != null ? board.soulsIconRenderer.transform.position : board.transform.position;
            target.z = 0f;
            dim.DOFade(0f, 0.5f);
            rc.glow.DOKill(); rc.glow.DOFade(0f, 0.4f);
            Vector3 mid = (center + target) * 0.5f; mid.y += 1.5f;
            var seq = DOTween.Sequence();
            seq.Append(root.transform.DOPath(new[] { center, mid, target }, 0.7f, PathType.CatmullRom, PathMode.Full3D).SetEase(Ease.InOutQuad));
            seq.Join(root.transform.DOScale(0.06f, 0.7f).SetEase(Ease.InQuad));
            yield return seq.WaitForCompletion();
        }
        finally
        {
            if (root != null) Destroy(root);
            if (dim != null) Destroy(dim.gameObject);
            s_treasureRevealCount = Mathf.Max(0, s_treasureRevealCount - 1);
        }
    }

    // ---------------------------------------------------------------- Lost Soul → almas

    private static bool IsLostSoulCard(CardData c) =>
        c != null && c.sourceScriptableObject != null && c.sourceScriptableObject.effects != null
        && c.sourceScriptableObject.effects.Exists(e => e is LootBecomesSoulEffect);

    /// <summary>Una carta de Loot que se convierte en alma (Lost Soul) vuela al contador de almas de su dueño: para él, desde
    /// su mano (abajo de la pantalla); para los demás, desde el abanico de cartas de ese jugador en el tablero.</summary>
    private void AnimateLostSoulToSouls(PlayerData p, CardData card)
    {
        if (p == null || card == null) return;
        if (IsLostSoulCard(card)) { StartCoroutine(TrackSoulFlight(LostSoulFlightRoutine(p, card, null))); return; }
        // Monstruo que da alma: vuela desde su espacio de monstruo a las almas de quien lo mató
        // (solo si sigue en su espacio: un alma robada a otro jugador no sale del tablero de monstruos)
        if (card.cardType == CardType.Monster || MonsterSlotManager.IsAttackableRoom(card)) // Gus: vuela desde el espacio de habitación
        {
            var from = MonsterSlotWorldPosition(card);
            if (from.HasValue) StartCoroutine(TrackSoulFlight(LostSoulFlightRoutine(p, card, from)));
        }
    }

    /// <summary>Almas volando ahora mismo (la consulta de cambiar de habitación espera a que lleguen).</summary>
    private static int s_soulFlights;
    internal static bool SoulFlightActive => s_soulFlights > 0;

    private IEnumerator TrackSoulFlight(IEnumerator inner)
    {
        s_soulFlights++;
        try { while (inner.MoveNext()) yield return inner.Current; }
        finally { s_soulFlights = Mathf.Max(0, s_soulFlights - 1); }
    }

    /// <summary>Espacio de monstruo donde está este monstruo (null si ya no está en ninguno).</summary>
    private static Vector3? MonsterSlotWorldPosition(CardData monster)
    {
        if (MonsterSlotManager.Instance != null)
            foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
            {
                var m = slot != null ? slot.CurrentMonster : null;
                if (m != null && (m == monster || m.cardId == monster.cardId)) return slot.transform.position;
            }
        return null;
    }

    private IEnumerator LostSoulFlightRoutine(PlayerData p, CardData card, Vector3? fromBoard)
    {
        var cam = Camera.main;
        if (cam == null) yield break;
        Sprite front = card.frontSprite;
        if (front == null && !string.IsNullOrEmpty(card.frontSpritePath)) front = Resources.Load<Sprite>(card.frontSpritePath);
        if (front == null) yield break;

        bool mine = IsLocalPlayer(p) && !fromBoard.HasValue; // desde el tablero (monstruo): siempre tamaño de carta del tablero
        Vector3 start;
        if (fromBoard.HasValue) start = fromBoard.Value;
        else if (mine) start = cam.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.06f, 10f));
        else
        {
            var fan = TryGetPlayerHandWorldPosition(p);
            start = fan ?? cam.ScreenToWorldPoint(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 10f));
        }
        start.z = 0f;
        Vector3 target = start;
        PlayerBoardDisplay board = null;
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(p.playerId, out board) && board != null)
            target = board.soulsIconRenderer != null ? board.soulsIconRenderer.transform.position : board.transform.position;
        target.z = 0f;

        var go = new GameObject("LostSoulFlight");
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = front;
        sr.sortingLayerID = TopSortingLayerId();
        sr.sortingOrder = 2500;
        float worldH = cam.orthographic ? cam.orthographicSize * 2f : 10f;
        float h = worldH * (mine ? 0.3f : fromBoard.HasValue ? 0.16f : 0.12f); // la mano propia es grande; el abanico ajeno, chico
        float spriteH = Mathf.Max(0.01f, front.bounds.size.y);
        float baseScale = h / spriteH;
        go.transform.position = start;
        go.transform.localScale = Vector3.one * baseScale * (mine || fromBoard.HasValue ? 1f : 0.6f);

        try
        {
            // sale de la mano/abanico, se agranda un poco en el aire y entra girando al contador de almas
            Vector3 mid = (start + target) * 0.5f;
            mid.y += worldH * 0.12f;
            var seq = DOTween.Sequence().SetUpdate(true); // tiempo real: si esta alma da la victoria, el juego se congela (timeScale 0)
            seq.Append(go.transform.DOScale(baseScale * (mine ? 1.1f : 1f), 0.25f).SetEase(Ease.OutBack));
            seq.Append(go.transform.DOPath(new[] { start, mid, target }, 0.75f, PathType.CatmullRom, PathMode.Full3D).SetEase(Ease.InOutQuad));
            seq.Join(go.transform.DOScale(baseScale * 0.08f, 0.75f).SetEase(Ease.InQuad));
            seq.Join(go.transform.DORotate(new Vector3(0f, 0f, 200f), 0.75f, RotateMode.FastBeyond360).SetEase(Ease.InQuad));
            seq.Join(sr.DOFade(0.6f, 0.75f).SetEase(Ease.InQuad));
            yield return seq.WaitForCompletion();
            if (board != null && board.soulsIconRenderer != null)
            {
                var icon = board.soulsIconRenderer.transform;
                icon.DOKill(true);
                icon.DOPunchScale(Vector3.one * 0.35f, 0.35f, 6, 0.6f).SetUpdate(true);
            }
        }
        finally
        {
            if (go != null) Destroy(go);
        }
    }
}
