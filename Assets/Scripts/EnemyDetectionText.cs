using TMPro;
using UnityEngine;

[RequireComponent(typeof(EnemyController))]
[AddComponentMenu("AI/Enemy Detection Text")]
public class EnemyDetectionText : MonoBehaviour
{
    [Tooltip("TextMeshPro label to drive. If left empty, one is created automatically as a child of this enemy.")]
    [SerializeField] private TMP_Text label;

    [Tooltip("Text shown while the player is detected inside the FOV/radius.")]
    [SerializeField] private string detectedText = "Enemy Detected!";

    [Tooltip("Font size used for the auto-created label.")]
    [SerializeField] private float fontSize = 4f;

    [Header("Reinforcements")]
    [Tooltip("Enemy prefab to spawn when the player is detected. If empty, this enemy clones itself.")]
    [SerializeField] private GameObject enemyPrefab;

    [Tooltip("How many extra enemies to spawn the first time the player is detected.")]
    [SerializeField] private int reinforcementCount = 2;

    [Tooltip("Distance (units) from the player at which the enemies arrange themselves, so they don't overlap.")]
    [SerializeField] private float formationRadius = 2f;

    [Tooltip("Whether this enemy is allowed to spawn reinforcements. Spawned clones get this disabled to avoid endless spawning.")]
    [SerializeField] private bool canSpawnReinforcements = true;

    private EnemyController enemyController;
    private bool hasSpawnedReinforcements;

    private void Awake()
    {
        enemyController = GetComponent<EnemyController>();

        if (label == null)
        {
            label = CreateLabel();
        }

        // Start empty; only fill in on detection.
        label.text = string.Empty;
    }

    private void OnEnable()
    {
        if (enemyController != null)
        {
            enemyController.PlayerDetectionChanged += HandleDetectionChanged;
            // Sync immediately in case detection state changed before we subscribed.
            HandleDetectionChanged(enemyController.PlayerDetected);
        }
    }

    private void OnDisable()
    {
        if (enemyController != null)
        {
            enemyController.PlayerDetectionChanged -= HandleDetectionChanged;
        }
    }

    private void HandleDetectionChanged(bool detected)
    {
        if (label != null)
        {
            label.text = detected ? detectedText : string.Empty;
        }

        if (detected)
        {
            TrySpawnReinforcements();
        }
    }

    /// <summary>Called on spawned clones so they never spawn reinforcements of their own.</summary>
    public void DisableReinforcementSpawning()
    {
        canSpawnReinforcements = false;
        hasSpawnedReinforcements = true;
    }

    private void TrySpawnReinforcements()
    {
        if (!canSpawnReinforcements || hasSpawnedReinforcements)
        {
            return;
        }

        hasSpawnedReinforcements = true;

        // The leader plus all spawned clones share one formation around the player.
        var squad = new System.Collections.Generic.List<EnemyController> { enemyController };

        for (int i = 0; i < reinforcementCount; i++)
        {
            EnemyController clone = SpawnOne();
            if (clone != null)
            {
                squad.Add(clone);
            }
        }

        AssignFormation(squad);
    }

    private EnemyController SpawnOne()
    {
        // Use the assigned prefab if present; otherwise clone this configured enemy so the
        // copy inherits identical detection/attack behavior and the wired-up label.
        GameObject source = enemyPrefab != null ? enemyPrefab : gameObject;
        GameObject spawned = Instantiate(source, transform.position, transform.rotation);
        spawned.name = $"{gameObject.name} (Reinforcement)";

        // Stop the clone from spawning its own reinforcements (prevents an infinite chain).
        var cloneText = spawned.GetComponent<EnemyDetectionText>();
        if (cloneText != null)
        {
            cloneText.DisableReinforcementSpawning();
        }

        var cloneController = spawned.GetComponent<EnemyController>();
        if (cloneController != null && enemyController != null)
        {
            // Share the patrol route so clones behave like the original if they lose the player.
            cloneController.Waypoints = enemyController.Waypoints;
        }

        return cloneController;
    }

    private void AssignFormation(System.Collections.Generic.List<EnemyController> squad)
    {
        int total = squad.Count;
        if (total == 0)
        {
            return;
        }

        // Spread the squad evenly around a circle so they surround the player without overlapping.
        for (int i = 0; i < total; i++)
        {
            float angle = (360f / total) * i * Mathf.Deg2Rad;
            Vector2 offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * formationRadius;
            squad[i].SetFormationOffset(offset);
        }
    }

    private TMP_Text CreateLabel()
    {
        var labelObject = new GameObject("DetectionLabel");
        labelObject.transform.SetParent(transform, false);
        labelObject.transform.localPosition = Vector3.zero;

        var text = labelObject.AddComponent<TextMeshPro>();
        text.text = string.Empty;
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Center;

        // Keep the world-space text a sensible size for a 2D scene.
        text.rectTransform.sizeDelta = new Vector2(4f, 1f);

        return text;
    }
}
