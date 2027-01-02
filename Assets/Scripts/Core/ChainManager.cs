using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum ChainLinkKind
{
    Loot = 0,        // carta de Loot jugada
    ItemAbility = 1, // habilidad/objeto activado
    Roll = 2,        // tirada de dado (eslabón base de un ataque o de un efecto)
    Trigger = 3,     // efecto pasivo de un objeto que entra solo en la cadena (no se puede cancelar)
}

public enum ChainLinkState
{
    Pending = 0,
    Resolving = 1,
    Resolved = 2,
    Cancelled = 3,
    Fizzled = 4,   // no tuvo efecto (p.ej. su objetivo ya no existe)
}

/// <summary>Un eslabón de la cadena (un elemento de la pila).</summary>
public class ChainLink
{
    public int id;
    public ChainLinkKind kind;
    public PlayerData owner;
    public CardData card;
    public int abilityIndex = -1;
    public TargetSelection target;
    public string label = "";
    public ChainLinkState state = ChainLinkState.Pending;
    /// <summary>Si resolve() devuelve false, se muestra como CANCELADO (X roja y temblor) en vez de "sin efecto": tirada de ataque contra un monstruo ya muerto.</summary>
    public bool fizzleAsCancelled;
    /// <summary>Tiradas: color en la cadena. 0 = efecto positivo (verde), 1 = ataque (rojo), 2 = efecto negativo (morado), 3 = recompensa (amarillo).</summary>
    public int rollCategory;

    /// <summary>Ejecuta el efecto al resolver. Devuelve false si no pudo (objetivo inválido => Fizzled). Solo servidor.</summary>
    public Func<bool> resolve;

    /// <summary>Se ejecuta (solo servidor) cuando le toca resolverse pero fue cancelado: p.ej. el Loot cancelado igual va al descarte.</summary>
    public Action onCancelled;

    // Tirada
    public int sides;
    public int rollValue;
    public int rollPreBuff;   // bufos que ya tenía al tirar (Meat!, The Empress...): se vuelven a sumar si la tirada se re-tira

    /// <summary>¿Se puede cancelar un eslabón así? No: habitaciones, efectos pasivos (Trigger) ni un Trinket que solo se vuelve objeto (no es un efecto activo).</summary>
    public static bool IsCancellable(ChainLinkKind kind, CardData card)
    {
        if (kind == ChainLinkKind.Trigger) return false;
        if (card != null && card.cardType == CardType.Room) return false;
        if (kind == ChainLinkKind.Loot && card != null && !card.isSingleUse) return false;
        return true;
    }

    public int OwnerIndex => owner != null ? owner.playerId : -1;
    public int CardId => card != null ? card.cardId : -1;
    /// <summary>Solo tiradas: la carta que originó la tirada (monstruo en combate, objeto, loot, habitación...), para mostrarla al hacer clic.</summary>
    public CardData sourceCard;
    public int SourceCardId => sourceCard != null ? sourceCard.cardId : -1;
}

/// <summary>
/// La pila (The Stack) de las reglas: los eslabones se agregan encima, la ventana de respuesta dura
/// WindowSeconds (se reinicia con cada eslabón nuevo y se cierra antes si todos los elegibles
/// pasan), y al cerrarse la cadena se resuelve de ARRIBA hacia ABAJO (LIFO). Lógica pura (sin
/// escena): GameManager la maneja en el servidor; en los clientes se usa solo como copia de estado
/// (métodos Mirror*). Si nadie puede responder, todo se resuelve de forma síncrona, sin esperar.
/// </summary>
public class ChainManager
{
    /// <summary>
    /// La ventana NO tiene temporizador visible: se cierra cuando todos los que pueden responder
    /// pasan (botón Pasar). Este valor es solo un tope de seguridad por si alguien se desconecta o
    /// se queda sin responder, para no trabar la partida.
    /// </summary>
    public const float WindowSeconds = 10f; // 10 s para responder (se reinicia con cada eslabón; se cierra antes si todos pasan). El reloj del turno la muestra
    public const float PauseBetweenLinks = 2.4f; // da tiempo a la animación de cada eslabón en ChainUI (brillo + salida)

    private readonly List<ChainLink> _links = new List<ChainLink>();
    private readonly HashSet<PlayerData> _passed = new HashSet<PlayerData>();
    private int _nextId = 1;
    private float _deadline;

    /// <summary>Jugadores que pueden responder ahora (lo provee GameManager).</summary>
    public Func<List<PlayerData>> GetResponders = () => new List<PlayerData>();
    /// <summary>Jugadores que deben pasar para cerrar una ventana ya abierta (todos los vivos). Si es null, solo los que pueden responder.</summary>
    public Func<List<PlayerData>> GetPassers = null;
    /// <summary>Reloj (inyectable para tests).</summary>
    public Func<float> Now = () => GameClock.Now;
    /// <summary>Alguien está eligiendo un objetivo: la ventana no se cierra mientras tanto (lo provee GameManager).</summary>
    public Func<bool> IsSomeoneBusy = () => false;
    /// <summary>Si devuelve true tras resolver un eslabón, la resolución espera (p.ej. un efecto que necesita que el jugador elija algo, como Sleight of Hand).</summary>
    public Func<bool> ResolutionHold = null;
    /// <summary>Animación de pantalla en curso (revelado de un tesoro ganado): la ventana de respuesta no se abre hasta que termine.</summary>
    public Func<bool> VisualHold = null;
    /// <summary>Espera antes de abrir la primera ventana (si es null se usa VisualHold). No incluye la animación de bufos de una tirada:
    /// esa se ve con la ventana ya abierta (antes la cadena quedaba ~5 s cerrada esperándola y nadie podía jugar cartas).</summary>
    public Func<bool> StartHold = null;
    /// <summary>Mientras devuelva true no se abren ventanas de respuesta: lo apilado se resuelve directamente (efectos de fin de turno).</summary>
    public Func<bool> SuppressWindows = null;

    public IReadOnlyList<ChainLink> Links => _links;
    public bool IsWindowOpen { get; private set; }
    public bool IsResolving { get; private set; }
    public bool IsRunning { get; private set; }
    public ChainLink CurrentLink { get; private set; }

    private float _extraResolutionDelay;
    /// <summary>Un efecto que reproduce una animación larga (reroll del dado) pide esperarla antes de resolver el siguiente eslabón.</summary>
    // Solo cuenta mientras se resuelve: antes quedaba "guardada" (p. ej. tesoro ganado o dado en el ÚLTIMO eslabón, o fuera de la cadena)
    // y la siguiente cadena se demoraba varios segundos de más entre dos eslabones
    public void AddResolutionDelay(float seconds) { if (IsResolving) _extraResolutionDelay = Mathf.Max(_extraResolutionDelay, seconds); }
    public float WindowRemaining => Mathf.Max(0f, _deadline - Now());

    // Eventos (en el servidor los dispara el motor; en clientes, los métodos Mirror*)
    public event Action<ChainLink, int> OnLinkAdded;          // eslabón, posición (0 = base)
    public event Action<float> OnWindowOpened;                // segundos
    public event Action<float> OnWindowRestarted;             // segundos
    public event Action OnWindowClosed;
    public event Action<ChainLink> OnLinkResolving;
    public event Action<ChainLink> OnLinkCancelled;
    public event Action<ChainLink, ChainLinkState> OnLinkResolved;
    public event Action OnChainClosed;

    public ChainLink FindLink(int id)
    {
        foreach (var l in _links) if (l.id == id) return l;
        return null;
    }

    /// <summary>Agrega un eslabón encima de la pila. Si la ventana está abierta, la reinicia.</summary>
    public ChainLink Add(ChainLink link)
    {
        link.id = _nextId++;
        link.state = ChainLinkState.Pending;
        _links.Add(link);
        OnLinkAdded?.Invoke(link, _links.Count - 1);
        if (IsWindowOpen)
        {
            _deadline = Now() + WindowSeconds;
            _passed.Clear(); // los demás pueden volver a responder al nuevo eslabón
            OnWindowRestarted?.Invoke(WindowSeconds);
        }
        return link;
    }

    private string PendingPassersText()
    {
        var list = GetPassers != null ? GetPassers() : GetResponders();
        var sb = new System.Text.StringBuilder();
        foreach (var p in list) if (!_passed.Contains(p)) sb.Append(p.playerName).Append('#').Append(p.playerId).Append(' ');
        return sb.Length == 0 ? "nadie" : sb.ToString().Trim();
    }

    /// <summary>El jugador renuncia a responder en esta ventana.</summary>
    public void Pass(PlayerData player)
    {
        if (IsWindowOpen && player != null)
        {
            _passed.Add(player);
            Debug.Log($"[Chain][DIAG] Pasa {player.playerName}#{player.playerId}. Pasaron: {_passed.Count}. Faltan: {PendingPassersText()}");
        }
    }

    /// <summary>
    /// Cancela un eslabón que esté POR DEBAJO de 'byLink' (lo que se resolverá después) y cuyo tipo
    /// esté permitido. Los costos ya pagados no se devuelven.
    /// </summary>
    public bool Cancel(int targetId, ChainLink byLink, ChainLinkKind[] allowedKinds)
    {
        var target = FindLink(targetId);
        if (target == null || byLink == null) return false;
        if (target.state == ChainLinkState.Cancelled || target.state == ChainLinkState.Resolved || target.state == ChainLinkState.Fizzled) return false;
        if (_links.IndexOf(target) >= _links.IndexOf(byLink)) return false; // solo lo que aún no resolvió y está debajo
        if (target.card != null && target.card.cardType == CardType.Room) return false; // las habitaciones no se pueden cancelar
        if (!ChainLink.IsCancellable(target.kind, target.card)) return false; // habitaciones, efectos pasivos y Trinkets no se cancelan
        if (allowedKinds != null && allowedKinds.Length > 0 && Array.IndexOf(allowedKinds, target.kind) < 0) return false;
        target.state = ChainLinkState.Cancelled;
        OnLinkCancelled?.Invoke(target);
        return true;
    }

    /// <summary>Dead Weight: cancela un eslabón pendiente sin importar su posición ni su tipo (la carta quedó silenciada).</summary>
    public bool ForceCancel(ChainLink l)
    {
        if (l == null || l.state != ChainLinkState.Pending || !_links.Contains(l)) return false;
        l.state = ChainLinkState.Cancelled;
        OnLinkCancelled?.Invoke(l);
        return true;
    }

    /// <summary>Cancela TODO lo que aún no se resolvió (Broken Ankh), sin importar el tipo. No toca el eslabón 'except' (el que se está resolviendo).</summary>
    public void CancelAllPending(ChainLink except)
    {
        foreach (var l in _links.ToArray())
        {
            if (l == except || l.state != ChainLinkState.Pending) continue;
            l.state = ChainLinkState.Cancelled;
            OnLinkCancelled?.Invoke(l);
        }
    }

    /// <summary>Eslabón de tirada más cercano POR DEBAJO de 'from' (el que modifican D6, The Bone...).</summary>
    public ChainLink FindRollLinkBelow(ChainLink from)
    {
        int start = from != null ? _links.IndexOf(from) - 1 : _links.Count - 1;
        for (int i = start; i >= 0; i--)
        {
            if (_links[i].kind == ChainLinkKind.Roll && _links[i].state == ChainLinkState.Pending) return _links[i];
        }
        return null;
    }

    /// <summary>Todas las tiradas pendientes POR DEBAJO de 'from', la más cercana primero (Gus: varias tiradas a la vez en la cadena).</summary>
    public List<ChainLink> PendingRollLinksBelow(ChainLink from)
    {
        var list = new List<ChainLink>();
        int start = from != null ? _links.IndexOf(from) - 1 : _links.Count - 1;
        for (int i = start; i >= 0; i--)
            if (_links[i].kind == ChainLinkKind.Roll && _links[i].state == ChainLinkState.Pending) list.Add(_links[i]);
        return list;
    }

    private bool _reopenWindow;
    private float _lastHoldSeconds; // cuánto retuvo la cadena el último eslabón al resolverse (ResolutionHold)
    /// <summary>
    /// Pide volver a abrir la ventana de respuesta cuando termine de resolverse el eslabón actual
    /// (p.ej. tras un reroll o un +1/-1 a la tirada, para poder responder al NUEVO valor antes de
    /// que se aplique). Lo que se juegue en esa ventana va encima de lo que queda y resuelve primero.
    /// </summary>
    public void RequestWindowReopen() { _reopenWindow = true; }

    /// <summary>Ventana de respuesta: sin tiempo, se cierra cuando todos los que pueden responder pasan (o nadie puede).</summary>
    private IEnumerator WindowPhase()
    {
        _passed.Clear();
        CurrentLink = null;
        if (SuppressWindows != null && SuppressWindows()) yield break; // el turno ya terminó: nadie puede responder

        // Se abre "tentativamente" para que CanActivate*/CanPlayLoot de los otros jugadores vean que
        // hay una ventana al calcular quién puede responder.
        IsWindowOpen = true;
        if (GetResponders().Count == 0)
        {
            IsWindowOpen = false;
            yield break;
        }

        _deadline = Now() + WindowSeconds;
        OnWindowOpened?.Invoke(WindowSeconds);
        while (Now() < _deadline)
        {
            if (IsSomeoneBusy != null && IsSomeoneBusy())
            {
                if (_deadline - Now() < 1f) _deadline = Now() + 1f; // no cerrar mientras alguien elige objetivo
                yield return null;
                continue;
            }
            var eligible = GetPassers != null ? GetPassers() : GetResponders();
            bool allPassed = true;
            foreach (var p in eligible)
            {
                if (!_passed.Contains(p)) { allPassed = false; break; }
            }
            if (eligible.Count == 0 || allPassed) break;
            yield return null;
        }
        IsWindowOpen = false;
        Debug.Log($"[Chain][DIAG] Ventana cerrada. Pasaron={_passed.Count}, faltaban={PendingPassersText()}, tiempoAgotado={Now() >= _deadline}");
        OnWindowClosed?.Invoke();
    }

    /// <summary>
    /// Corrutina principal: (opcional) ventana de respuesta y luego resolución LIFO. Si no hay
    /// nadie que pueda responder y hay un solo eslabón, no cede el control (resuelve síncrono).
    /// </summary>
    public IEnumerator Run()
    {
        IsRunning = true;
        _extraResolutionDelay = 0f;
        var startHold = StartHold ?? VisualHold;
        while (startHold != null && startHold()) yield return null;

        // Ventana de respuesta inicial (si alguien puede responder)
        var window = WindowPhase();
        while (window.MoveNext()) yield return window.Current;

        // Resolución LIFO
        IsResolving = true;
        while (_links.Count > 0)
        {
            var link = _links[_links.Count - 1];
            CurrentLink = link;
            ChainLinkState result;
            if (link.state == ChainLinkState.Cancelled)
            {
                try { link.onCancelled?.Invoke(); }
                catch (Exception ex) { Debug.LogError($"[Chain] Error en onCancelled de '{link.label}': {ex}"); }
                result = ChainLinkState.Cancelled;
            }
            else
            {
                Debug.Log($"[Chain][DIAG] Resuelve eslabón {link.id} ({link.kind}) '{link.label}'");
                link.state = ChainLinkState.Resolving;
                OnLinkResolving?.Invoke(link);
                bool ok = true;
                float resolveStart = Now();
                try { ok = link.resolve == null || link.resolve(); }
                catch (Exception ex) { Debug.LogError($"[Chain] Error resolviendo '{link.label}': {ex}"); }
                result = ok ? ChainLinkState.Resolved : (link.fizzleAsCancelled ? ChainLinkState.Cancelled : ChainLinkState.Fizzled);
                // Un efecto puede pedir que la cadena espere (interacción del jugador): el eslabón sigue "resolviéndose" a la vista de todos hasta que termine
                while (ResolutionHold != null && ResolutionHold()) yield return null;
                yield return null; // el revelado de un tesoro ganado al resolver arranca en este frame
                while (VisualHold != null && VisualHold()) yield return null; // se ve el tesoro completo antes de seguir / responder
                _lastHoldSeconds = Now() - resolveStart;
            }
            link.state = result;
            OnLinkResolved?.Invoke(link, result);
            _links.Remove(link); // por referencia: la resolución pudo apilar eslabones nuevos encima

            if (_links.Count > 0)
            {
                // Pausa corta entre eslabones para que la resolución se pueda seguir en pantalla
                // Si el eslabón ya retuvo la cadena un buen rato (animación del dado, una elección), no se suma la pausa completa encima:
                // así el botón de pasar aparece apenas termina la tirada
                float pause = Mathf.Max(0.6f, PauseBetweenLinks - _lastHoldSeconds);
                _lastHoldSeconds = 0f;
                float end = Now() + pause + _extraResolutionDelay;
                _extraResolutionDelay = 0f;
                while (Now() < end) yield return null;

                // La tirada cambió (reroll / +-N): dejar responder al NUEVO valor antes de aplicarlo
                if (_reopenWindow)
                {
                    _reopenWindow = false;
                    IsResolving = false;
                    var again = WindowPhase();
                    while (again.MoveNext()) yield return again.Current;
                    IsResolving = true;
                }
            }
            else
            {
                _reopenWindow = false;
                _extraResolutionDelay = 0f;
            }
        }
        CurrentLink = null;
        IsResolving = false;
        IsRunning = false;
        OnChainClosed?.Invoke();
    }

    // ---------------------------------------------------------------- Copia de estado en clientes

    public void MirrorAdd(ChainLink link, int position)
    {
        if (FindLink(link.id) != null) return;
        if (position < 0 || position > _links.Count) position = _links.Count;
        _links.Insert(position, link);
        OnLinkAdded?.Invoke(link, position);
    }

    public void MirrorWindow(bool open, float seconds)
    {
        bool was = IsWindowOpen;
        IsWindowOpen = open;
        if (open)
        {
            _deadline = Now() + seconds;
            if (was) OnWindowRestarted?.Invoke(seconds); else OnWindowOpened?.Invoke(seconds);
        }
        else if (was)
        {
            OnWindowClosed?.Invoke();
        }
    }

    public void MirrorCancelled(int id)
    {
        var l = FindLink(id);
        if (l == null) return;
        l.state = ChainLinkState.Cancelled;
        OnLinkCancelled?.Invoke(l);
    }

    public void MirrorResolving(int id)
    {
        var l = FindLink(id);
        if (l == null) return;
        IsResolving = true;
        CurrentLink = l;
        l.state = ChainLinkState.Resolving;
        OnLinkResolving?.Invoke(l);
    }

    public void MirrorResolved(int id, ChainLinkState state)
    {
        var l = FindLink(id);
        if (l == null) return;
        l.state = state;
        OnLinkResolved?.Invoke(l, state);
        _links.Remove(l);
    }

    public void MirrorClosed()
    {
        _links.Clear();
        IsWindowOpen = false;
        IsResolving = false;
        CurrentLink = null;
        OnChainClosed?.Invoke();
    }
}
