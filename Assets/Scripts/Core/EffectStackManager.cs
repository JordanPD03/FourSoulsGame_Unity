using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gestiona la pila (stack) de efectos y el sistema de prioridad.
/// Un jugador con prioridad puede añadir un efecto (o grupo de efectos) a la pila o pasar.
/// Cuando todos los jugadores consecutivos pasan sin añadir nada nuevo, se resuelve el tope.
/// Tras cada resolución, el jugador ACTIVO recupera la prioridad y el ciclo reinicia.
/// </summary>
public class EffectStackManager : MonoBehaviour
{
    /// <summary>
    /// Entrada individual en la pila de efectos.
    /// </summary>
    public class StackEntry
    {
        public PlayerData sourcePlayer;          // Quien añadió el efecto
        public CardData sourceCard;              // Carta (opcional) que origina el efecto
        public List<CardEffect> effects;         // Lista de efectos (si la carta tiene varios)
        public TargetSelection target;           // Objetivo seleccionado (si aplica)
        public string description;               // Texto amigable para UI
        public System.Action onBeforeResolve;    // Hook opcional (costos, checks finales)
        public System.Action onAfterResolve;     // Hook opcional (cleanup, descarte, etc.)
        public bool autoResolveIfIdle = false;   // Si true, se resolverá automáticamente tras ventana de respuesta
        public float responseWindowSeconds = -1; // Si >0, override del tiempo de respuesta. -1 usa default del manager

        public StackEntry(PlayerData player, CardData card, List<CardEffect> fx, TargetSelection t, string desc)
        {
            sourcePlayer = player;
            sourceCard = card;
            effects = fx ?? new List<CardEffect>();
            target = t;
            description = desc;
        }
    }

    private readonly List<StackEntry> _stack = new List<StackEntry>();

    // Eventos
    public event System.Action<List<StackEntry>> OnStackChanged;      // Se disparará al añadir / remover
    public event System.Action<StackEntry> OnEffectResolved;          // Cada vez que se resuelve un entry
    public event System.Action<int> OnPriorityChanged;                // Índice de jugador con prioridad

    private GameManager _gameManager;
    private int _currentPriorityPlayerIndex = -1; // Jugador que puede actuar ahora
    private int _passesInARow = 0;                // Conteo de pases consecutivos
    private bool _resolutionInProgress = false;
    private int _stackVersion = 0;                // Incrementa en cada push para detectar actividad
    private Coroutine _responseWindowRoutine = null;

    [Tooltip("Tiempo por defecto (segundos) que se espera por respuestas antes de auto-resolver entradas marcadas")]
    public float defaultResponseWindowSeconds = 5f;

    public IReadOnlyList<StackEntry> CurrentStack => _stack;
    public int CurrentPriorityPlayerIndex => _currentPriorityPlayerIndex;

    private void Awake()
    {
        _gameManager = GameManager.Instance;
    }

    /// <summary>
    /// Inicializa la prioridad al iniciar el turno (jugador activo obtiene prioridad).
    /// </summary>
    public void BeginTurnPriority()
    {
        _currentPriorityPlayerIndex = _gameManager != null ? _gameManager.GetCurrentPlayer().playerId : 0;
        _passesInARow = 0;
        OnPriorityChanged?.Invoke(_currentPriorityPlayerIndex);
    }

    /// <summary>
    /// Añade una entrada a la pila y transfiere prioridad al jugador que la añadió.
    /// Reinicia cadena de pases.
    /// </summary>
    public void Push(StackEntry entry)
    {
        if (entry == null) return;
        _stack.Add(entry);
        _stackVersion++;
        _passesInARow = 0;
        // El jugador que añade obtiene prioridad nuevamente (puede responder sobre su propio efecto)
        if (entry.sourcePlayer != null)
        {
            _currentPriorityPlayerIndex = entry.sourcePlayer.playerId;
            OnPriorityChanged?.Invoke(_currentPriorityPlayerIndex);
        }
        OnStackChanged?.Invoke(new List<StackEntry>(_stack));
    // Debug.Log($"[Stack] PUSH: {entry.description}. Size={_stack.Count}");

        // Reiniciar ventana de respuesta si esta entrada lo requiere
        if (entry.autoResolveIfIdle)
        {
            StartResponseWindow(entry);
        }
        else
        {
            // Si el tope no requiere ventana, cancelamos cualquier timer previo
            StopResponseWindow();
        }
    }

    /// <summary>
    /// El jugador con prioridad pasa. Si todos pasan en secuencia (igual al número de jugadores), se resuelve el tope.
    /// </summary>
    public void PassPriority()
    {
        if (_gameManager == null) return;
        int playerCount = _gameManager.GetAllPlayers().Count;
        _passesInARow++;
        // Avanzar prioridad al siguiente jugador (orden de turnos)
        var ordered = _gameManager.GetAllPlayers();
        int idxInOrdered = ordered.FindIndex(p => p.playerId == _currentPriorityPlayerIndex);
        int nextIdx = (idxInOrdered + 1) % ordered.Count;
        _currentPriorityPlayerIndex = ordered[nextIdx].playerId;
        OnPriorityChanged?.Invoke(_currentPriorityPlayerIndex);
    // Debug.Log($"[Stack] PASS de jugador {ordered[idxInOrdered].playerName}. Passes={_passesInARow}/{playerCount}");
        if (_passesInARow >= playerCount)
        {
            // Todos pasaron sin añadir: resolver tope
            _passesInARow = 0; // reset para siguiente ciclo
            ResolveTop();
        }
        else
        {
            // Si el tope es auto-resoluble, mantener/reiniciar la ventana de respuesta
            if (_stack.Count > 0 && _stack[_stack.Count - 1].autoResolveIfIdle)
            {
                StartResponseWindow(_stack[_stack.Count - 1]);
            }
        }
    }

    /// <summary>
    /// Resuelve el tope de la pila (último añadido). Después de resolver, el jugador ACTIVO recupera prioridad.
    /// </summary>
    public void ResolveTop()
    {
        if (_resolutionInProgress) return;
        if (_stack.Count == 0)
        {
            // Debug.Log("[Stack] ResolveTop llamado con pila vacía");
            // Prioridad vuelve al jugador activo
            if (_gameManager != null && _gameManager.GetCurrentPlayer() != null)
            {
                _currentPriorityPlayerIndex = _gameManager.GetCurrentPlayer().playerId;
                OnPriorityChanged?.Invoke(_currentPriorityPlayerIndex);
            }
            return;
        }

        _resolutionInProgress = true;
        StopResponseWindow();
        var entry = _stack[_stack.Count - 1];
        _stack.RemoveAt(_stack.Count - 1);
        OnStackChanged?.Invoke(new List<StackEntry>(_stack));
    // Debug.Log($"[Stack] RESOLVE: {entry.description}");

        entry.onBeforeResolve?.Invoke();
        // Ejecutar lista de efectos
        if (entry.effects != null)
        {
            foreach (var fx in entry.effects)
            {
                if (fx == null) continue;
                try
                {
                    fx.Execute(entry.sourcePlayer, entry.sourceCard, _gameManager, entry.target);
                }
                catch (System.Exception ex)
                {
                    Debug.LogError($"[Stack] Error ejecutando efecto '{fx.effectName}': {ex.Message}");
                }
            }
        }
        entry.onAfterResolve?.Invoke();
        OnEffectResolved?.Invoke(entry);

        // Regresar prioridad al jugador ACTIVO del turno
        if (_gameManager != null && _gameManager.GetCurrentPlayer() != null)
        {
            _currentPriorityPlayerIndex = _gameManager.GetCurrentPlayer().playerId;
            OnPriorityChanged?.Invoke(_currentPriorityPlayerIndex);
        }
        _resolutionInProgress = false;

        // Si queda una entrada en tope y es auto-resoluble, arrancar ventana
        if (_stack.Count > 0 && _stack[_stack.Count - 1].autoResolveIfIdle)
        {
            StartResponseWindow(_stack[_stack.Count - 1]);
        }
    }

    /// <summary>
    /// Limpia completamente la pila (p.ej. al finalizar turno).
    /// </summary>
    public void ClearAll()
    {
        _stack.Clear();
        OnStackChanged?.Invoke(new List<StackEntry>(_stack));
    // Debug.Log("[Stack] CLEAR");
        StopResponseWindow();
    }

    private void StartResponseWindow(StackEntry entry)
    {
        StopResponseWindow();
        _responseWindowRoutine = StartCoroutine(ResponseWindowRoutine(_stackVersion, entry));
    }

    private void StopResponseWindow()
    {
        if (_responseWindowRoutine != null)
        {
            StopCoroutine(_responseWindowRoutine);
            _responseWindowRoutine = null;
        }
    }

    private System.Collections.IEnumerator ResponseWindowRoutine(int observedVersion, StackEntry observedEntry)
    {
        float wait = observedEntry != null && observedEntry.responseWindowSeconds > 0f
            ? observedEntry.responseWindowSeconds
            : defaultResponseWindowSeconds;

        float elapsed = 0f;
        while (elapsed < wait)
        {
            // Si hubo nueva actividad en la pila, cancelar
            if (_stackVersion != observedVersion)
            {
                yield break;
            }
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        // Sin actividad dentro de la ventana: resolver tope si sigue siendo el mismo
        if (_stack.Count > 0 && _stack[_stack.Count - 1] == observedEntry)
        {
            // Debug.Log($"[Stack] Auto-resolve tras {wait:0.##}s sin respuestas: {observedEntry.description}");
            ResolveTop();
        }
    }
}
