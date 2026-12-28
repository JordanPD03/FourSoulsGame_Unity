using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI para lanzar un dado en una ventana centrada con animación.
/// - Puede usar sprites de caras (1..N) o modo numérico de respaldo.
/// - Muestra una superposición que bloquea la interacción temporalmente.
/// - Devuelve el resultado vía callback al finalizar.
/// </summary>
public class DiceRollerUI : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private CanvasGroup overlayGroup;   // Panel de fondo semitransparente
    [SerializeField] private RectTransform windowRoot;   // Ventana centrada
    [SerializeField] private Image diceImage;            // Imagen del dado

    [Header("Sprites de caras")]
    [Tooltip("Lista de sprites para las caras del dado. El índice 0 representa la cara 1.")]
    [SerializeField] private List<Sprite> diceFaceSprites = new List<Sprite>();

    [Header("Animación")]
    [SerializeField] private float overlayFadeDuration = 0.15f;
    [SerializeField] private float windowPopScale = 1.06f;
    [SerializeField] private float windowPopDuration = 0.18f;
    [SerializeField] private float rollDuration = 1.0f;   // duración total del "agitado"
    [SerializeField] private float faceShuffleInterval = 0.06f; // tiempo entre cambios de cara
    [SerializeField] private float resultHoldDuration = 0.8f;   // cuánto tiempo se muestra antes de ocultar

    private bool isRolling = false;
    public bool IsOverlayVisible => overlayGroup != null && overlayGroup.alpha > 0.99f;
    /// <summary>true desde que se pide una tirada hasta que termina su animación (incluye la espera a que la cadena se retire).</summary>
    public bool IsRolling => isRolling;

    private void Reset()
    {
        // Intentar autocompletar referencias al crear el componente
        overlayGroup = GetComponentInChildren<CanvasGroup>();
        if (overlayGroup != null)
        {
            overlayGroup.alpha = 0;
            overlayGroup.blocksRaycasts = false;
            overlayGroup.interactable = false;
        }
    }

    private void Awake()
    {
        if (overlayGroup != null)
        {
            overlayGroup.alpha = 0f;
            overlayGroup.blocksRaycasts = false;
            overlayGroup.interactable = false;
        }
        if (windowRoot != null)
        {
            windowRoot.localScale = Vector3.one;
            windowRoot.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// Lanza un dado de "sides" caras y muestra una animación.
    /// Invoca el callback con el resultado (1..sides) al finalizar.
    /// </summary>
    /// <summary>Duración aproximada de una animación completa de tirada (fade + pop + agitado + resultado + fade).</summary>
    public float EstimatedDuration => overlayFadeDuration * 2f + windowPopDuration + rollDuration + resultHoldDuration + 0.2f;

    public void RollDice(int sides = 6, Action<int> onComplete = null)
    {
        RollDice(sides, onComplete, null);
    }

    /// <summary>
    /// Igual que RollDice, pero si se pasa forcedResult, la animación (agitado/permutado de
    /// caras) se reproduce igual que siempre, pero el resultado final queda fijado a ese
    /// valor en vez de a uno aleatorio. Se usa en el prototipo de red: el servidor es quien
    /// realmente tira el dado (con Random real); a los clientes se les manda ese resultado
    /// ya conocido para que puedan reproducir la MISMA animación visual terminando en el
    /// valor correcto, en vez de quedarse sin ver ninguna animación de dado.
    /// </summary>
    // Tiradas pedidas mientras otra se anima: antes se DESCARTABAN (y su callback nunca llegaba: el combate o la cadena se quedaban
    // esperando para siempre, p.ej. la tirada de ataque justo después de la de Bob's Brain). Ahora esperan su turno.
    private readonly System.Collections.Generic.Queue<(int sides, Action<int> cb, int? forced)> _pending = new System.Collections.Generic.Queue<(int, Action<int>, int?)>();

    public void RollDice(int sides, Action<int> onComplete, int? forcedResult)
    {
        if (isRolling)
        {
            _pending.Enqueue((sides, onComplete, forcedResult));
            return;
        }
        if (sides < 2)
            sides = 2;

        isRolling = true; // la cadena se desvanece desde ya; el dado empieza cuando su panel haya desaparecido
        StartCoroutine(RollRoutine(sides, onComplete, forcedResult));
    }

    private IEnumerator RollRoutine(int sides, Action<int> onComplete, int? forcedResult = null)
    {
        isRolling = true;

        // Si el panel de la cadena sigue en pantalla, esperar a que se haya retirado (tope de 1.5 s por seguridad)
        float waited = 0f;
        while (ChainUI.Instance != null && ChainUI.Instance.IsPanelVisible && waited < 0.5f)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }

        // Preparar UI
        if (diceImage != null)
        {
            diceImage.enabled = true;
            // Establecer sprite inicial si hay disponibles
            if (diceFaceSprites != null && diceFaceSprites.Count > 0)
                diceImage.sprite = diceFaceSprites[0];
        }

        if (windowRoot != null) windowRoot.gameObject.SetActive(true);

        if (overlayGroup != null)
        {
            overlayGroup.DOKill();
            overlayGroup.blocksRaycasts = true;
            overlayGroup.interactable = true;
            yield return overlayGroup.DOFade(1f, overlayFadeDuration).WaitForCompletion();
        }

        if (windowRoot != null)
        {
            windowRoot.DOKill();
            windowRoot.localScale = Vector3.one;
            yield return windowRoot.DOPunchScale(Vector3.one * (windowPopScale - 1f), windowPopDuration, 10, 0.8f)
                                   .SetUpdate(true)
                                   .WaitForCompletion();
        }

        // Animación de "agitar" y permutar caras rápidamente
        float t = 0f;
        float nextShuffle = 0f;
        System.Random rng = new System.Random();

        // Si no hay sprites suficientes o sides>sprites, usaremos texto numérico
        bool useNumeric = diceFaceSprites == null || diceFaceSprites.Count < Mathf.Min(6, sides);

        AudioManager.Play("dice_roll", 1f, 0.06f, 0.15f);
        // Pequeño shake
        if (windowRoot != null)
        {
            windowRoot.DOShakeRotation(rollDuration, new Vector3(0, 0, 10f), vibrato: 20, randomness: 90f, fadeOut: true);
        }

        while (t < rollDuration)
        {
            t += Time.unscaledDeltaTime; // UI animaciones en tiempo no escalado
            nextShuffle -= Time.unscaledDeltaTime;
            if (nextShuffle <= 0f)
            {
                int face = rng.Next(1, sides + 1);
                ApplyFace(face, useNumeric);
                nextShuffle = faceShuffleInterval;
            }
            yield return null;
        }

        // Resultado final: el forzado (si vino uno) o uno al azar como siempre
        int result = forcedResult ?? UnityEngine.Random.Range(1, sides + 1);
        ApplyFace(result, useNumeric);
        AudioManager.Play("dice_land", 1f, 0.03f, 0.1f);

        // Pop del resultado
        if (diceImage != null && diceImage.enabled)
            diceImage.transform.DOPunchScale(Vector3.one * 0.1f, 0.2f, 10, 0.9f);

        yield return new WaitForSecondsRealtime(resultHoldDuration);

        // Ocultar
        if (overlayGroup != null)
        {
            overlayGroup.DOKill();
            yield return overlayGroup.DOFade(0f, overlayFadeDuration).WaitForCompletion();
            overlayGroup.blocksRaycasts = false;
            overlayGroup.interactable = false;
        }
        if (windowRoot != null)
        {
            windowRoot.gameObject.SetActive(false);
        }

        isRolling = false;
        try { onComplete?.Invoke(result); }
        finally
        {
            if (!isRolling && _pending.Count > 0)
            {
                var next = _pending.Dequeue();
                RollDice(next.sides, next.cb, next.forced);
            }
        }
    }

    // ---------------------------------------------------------------- Varios dados a la vez (Mutant Spider)

    /// <summary>Anima varios dados a la vez (uno por resultado, en fila), terminando cada uno en su valor. onDone al ocultarse.</summary>
    public void RollMultiDice(int sides, int[] results, Action onDone)
    {
        if (results == null || results.Length == 0) { onDone?.Invoke(); return; }
        StartCoroutine(MultiRollRoutine(Mathf.Max(2, sides), results, onDone));
    }

    private IEnumerator MultiRollRoutine(int sides, int[] results, Action onDone)
    {
        while (isRolling) yield return null; // espera a la tirada que se esté animando
        isRolling = true;
        float waited = 0f;
        while (ChainUI.Instance != null && ChainUI.Instance.IsPanelVisible && waited < 0.5f) { waited += Time.unscaledDeltaTime; yield return null; }

        var dice = new List<Image>();
        Vector2 basePos = Vector2.zero;
        Vector3 baseScale = Vector3.one;
        RectTransform baseRt = diceImage != null ? diceImage.rectTransform : null;
        Vector2 windowSize = windowRoot != null ? windowRoot.sizeDelta : Vector2.zero;
        if (diceImage != null)
        {
            diceImage.enabled = true;
            basePos = baseRt.anchoredPosition;
            baseScale = baseRt.localScale;
            dice.Add(diceImage);
            for (int i = 1; i < results.Length; i++)
            {
                var go = Instantiate(diceImage.gameObject, diceImage.transform.parent, false);
                go.name = "ExtraDie" + i;
                dice.Add(go.GetComponent<Image>());
            }
            // En fila, centrados, un poco más chicos para que entren
            float w = baseRt.rect.width * baseScale.x;
            float scale = results.Length > 2 ? 0.8f : 1f;
            float step = w * scale * 1.15f;
            for (int i = 0; i < dice.Count; i++)
            {
                var rt = dice[i].rectTransform;
                rt.localScale = baseScale * scale;
                rt.anchoredPosition = basePos + new Vector2((i - (dice.Count - 1) * 0.5f) * step, 0f);
            }
            // La ventana se ensancha para que entren todos los dados (se restaura al terminar)
            if (windowRoot != null)
            {
                float row = step * (dice.Count - 1) + w * scale;
                float need = row + w * scale * 0.6f;
                if (need > windowRoot.rect.width) windowRoot.sizeDelta = new Vector2(windowSize.x + (need - windowRoot.rect.width), windowSize.y);
            }
        }
        if (windowRoot != null) windowRoot.gameObject.SetActive(true);
        if (overlayGroup != null)
        {
            overlayGroup.DOKill();
            overlayGroup.blocksRaycasts = true;
            overlayGroup.interactable = true;
            yield return overlayGroup.DOFade(1f, overlayFadeDuration).WaitForCompletion();
        }
        if (windowRoot != null)
        {
            windowRoot.DOKill();
            windowRoot.localScale = Vector3.one;
            yield return windowRoot.DOPunchScale(Vector3.one * (windowPopScale - 1f), windowPopDuration, 10, 0.8f).SetUpdate(true).WaitForCompletion();
        }

        bool useNumeric = diceFaceSprites == null || diceFaceSprites.Count < Mathf.Min(6, sides);
        AudioManager.Play("dice_roll", 1f, 0.06f, 0.15f);
        foreach (var d in dice) d.transform.DOShakeRotation(rollDuration, new Vector3(0, 0, 14f), vibrato: 20, randomness: 90f, fadeOut: true);
        float t = 0f, nextShuffle = 0f;
        var rng = new System.Random();
        while (t < rollDuration)
        {
            t += Time.unscaledDeltaTime;
            nextShuffle -= Time.unscaledDeltaTime;
            if (nextShuffle <= 0f)
            {
                foreach (var d in dice) ApplyFaceTo(d, rng.Next(1, sides + 1), useNumeric);
                nextShuffle = faceShuffleInterval;
            }
            yield return null;
        }
        for (int i = 0; i < dice.Count; i++)
        {
            ApplyFaceTo(dice[i], results[i], useNumeric);
            dice[i].transform.localRotation = Quaternion.identity;
            dice[i].transform.DOPunchScale(Vector3.one * 0.1f, 0.2f, 10, 0.9f);
        }
        AudioManager.Play("dice_land", 1f, 0.03f, 0.1f);
        yield return new WaitForSecondsRealtime(resultHoldDuration + 0.6f); // un poco más: hay 4 resultados que mirar

        if (overlayGroup != null)
        {
            overlayGroup.DOKill();
            yield return overlayGroup.DOFade(0f, overlayFadeDuration).WaitForCompletion();
            overlayGroup.blocksRaycasts = false;
            overlayGroup.interactable = false;
        }
        if (windowRoot != null) { windowRoot.gameObject.SetActive(false); windowRoot.sizeDelta = windowSize; }
        for (int i = 1; i < dice.Count; i++) if (dice[i] != null) { dice[i].transform.DOKill(); Destroy(dice[i].gameObject); }
        if (baseRt != null) { baseRt.DOKill(); baseRt.anchoredPosition = basePos; baseRt.localScale = baseScale; baseRt.localRotation = Quaternion.identity; }

        isRolling = false;
        try { onDone?.Invoke(); }
        finally
        {
            if (!isRolling && _pending.Count > 0)
            {
                var next = _pending.Dequeue();
                RollDice(next.sides, next.cb, next.forced);
            }
        }
    }

    private void ApplyFaceTo(Image img, int value, bool useNumeric)
    {
        if (img == null) return;
        img.enabled = true;
        if (!useNumeric && diceFaceSprites != null && value >= 1 && diceFaceSprites.Count >= value) img.sprite = diceFaceSprites[value - 1];
        else if (diceFaceSprites != null && diceFaceSprites.Count > 0) img.sprite = diceFaceSprites[0];
    }

    /// <summary>Sprite de la cara 'value' (1..N) o null si no hay sprites configurados.</summary>
    public Sprite GetFaceSprite(int value)
    {
        if (diceFaceSprites == null || value < 1 || value > diceFaceSprites.Count) return null;
        return diceFaceSprites[value - 1];
    }

    private void ApplyFace(int value, bool useNumeric)
    {
        if (!useNumeric && diceImage != null && diceFaceSprites != null && diceFaceSprites.Count >= value)
        {
            // Mostrar sprite de cara
            diceImage.enabled = true;
            diceImage.sprite = diceFaceSprites[value - 1]; // índice 0 => cara 1
        }
        else
        {
            // Modo sin sprites: mostrar sprite por defecto o último disponible
            if (diceImage != null)
            {
                diceImage.enabled = true;
                // Si hay al menos un sprite, usar el primero como placeholder
                if (diceFaceSprites != null && diceFaceSprites.Count > 0)
                {
                    diceImage.sprite = diceFaceSprites[0];
                }
            }
        }
    }

    /// <summary>
    /// Muestra u oculta el overlay de fondo con la misma animación usada al lanzar el dado.
    /// Puede usarse por otros flujos (p.ej., selección de descarte) para unificar estilo visual.
    /// </summary>
    public void SetOverlay(bool on)
    {
        if (overlayGroup == null) return;
        overlayGroup.DOKill();
        overlayGroup.blocksRaycasts = on;
        overlayGroup.interactable = on;
        float target = on ? 1f : 0f;
        overlayGroup.DOFade(target, overlayFadeDuration).SetUpdate(true);
        if (!on && windowRoot != null)
        {
            // Asegurar que la ventana del dado no quede activa accidentalmente si solo queríamos el overlay
            windowRoot.gameObject.SetActive(false);
        }
    }
}
