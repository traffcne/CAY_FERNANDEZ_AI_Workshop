using UnityEngine;

[AddComponentMenu("AI/Enemy Controller")]
public class EnemyController : MonoBehaviour
{
    private enum State
    {
        Patrol,
        Chase,
        Attack
    }

    [Header("Patrol")]
    [Tooltip("Waypoints the enemy moves between, in order. Assign in the Inspector.")]
    [SerializeField] private Transform[] waypoints;

    [Tooltip("Movement speed in units per second while patrolling.")]
    [SerializeField] private float moveSpeed = 2f;

    [Tooltip("How close (in units) the enemy must be to a waypoint to count as 'arrived'.")]
    [SerializeField] private float arriveThreshold = 0.05f;

    [Tooltip("Seconds to wait at each waypoint before moving on.")]
    [SerializeField] private float pauseDuration = 1f;

    [Tooltip("If true, the patrol loops back to the first waypoint; otherwise it ping-pongs.")]
    [SerializeField] private bool loop = true;

    [Tooltip("Flip the sprite to face the direction of travel.")]
    [SerializeField] private bool faceMoveDirection = true;

    [Header("Detection")]
    [Tooltip("Tag used to identify the player target.")]
    [SerializeField] private string playerTag = "Player";

    [Tooltip("Maximum distance (in units) at which the player can be detected.")]
    [SerializeField] private float detectionRadius = 5f;

    [Tooltip("Total field-of-view cone angle (degrees) centered on the facing direction.")]
    [Range(0f, 360f)]
    [SerializeField] private float fieldOfViewAngle = 90f;

    [Tooltip("Speed (units/second) used when chasing the player.")]
    [SerializeField] private float chaseSpeed = 3.5f;

    [Tooltip("Optional layers that block line of sight to the player (walls, etc.). Leave empty to skip the check.")]
    [SerializeField] private LayerMask obstacleMask;

    [Header("Attack")]
    [Tooltip("Distance (in units) at which the enemy stops and attacks the player.")]
    [SerializeField] private float attackRange = 1f;

    [Tooltip("Seconds between attack actions while in range.")]
    [SerializeField] private float attackInterval = 1f;

    [Tooltip("Seconds of continuous attacking required before the player is considered dead.")]
    [SerializeField] private float timeToKill = 3f;

    [Tooltip("Color applied to the player's sprite once killed.")]
    [SerializeField] private Color deadColor = Color.blue;

    [Tooltip("Horizontal distance (units) the enemy sways left/right as an attack animation.")]
    [SerializeField] private float attackSwayDistance = 0.15f;

    [Tooltip("Speed of the left/right attack sway.")]
    [SerializeField] private float attackSwaySpeed = 12f;

    private State state = State.Patrol;
    private int currentIndex;
    private int direction = 1;
    private float pauseTimer;
    private float attackTimer;
    private float continuousAttackTime;
    private float attackSwayTime;
    private Vector3 attackAnchor;
    private bool playerKilled;
    private SpriteRenderer spriteRenderer;
    private SpriteRenderer playerSprite;
    private Transform player;
    private Vector2 facingDirection = Vector2.right;

    /// <summary>True while the player is within the detection radius AND inside the field-of-view cone.</summary>
    public bool PlayerDetected { get; private set; }

    /// <summary>Raised when <see cref="PlayerDetected"/> changes. The argument is the new value.</summary>
    public event System.Action<bool> PlayerDetectionChanged;

    // World-space offset (relative to the player) this enemy tries to occupy when
    // chasing/attacking. Used to spread multiple enemies around the player so they
    // don't pile onto the same spot. Zero means "go straight to the player".
    private Vector2 formationOffset = Vector2.zero;

    /// <summary>Waypoints used while patrolling. Exposed so spawners can copy them to clones.</summary>
    public Transform[] Waypoints
    {
        get => waypoints;
        set => waypoints = value;
    }

    /// <summary>Sets the position this enemy holds around the player while chasing/attacking.</summary>
    public void SetFormationOffset(Vector2 offset)
    {
        formationOffset = offset;
    }

    // The point this enemy actually moves toward / stops at: the player plus its slot offset.
    private Vector3 GoalPosition =>
        player != null ? player.position + (Vector3)formationOffset : transform.position;

    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
    }

    private void Start()
    {
        // Waypoints are optional: with none, the enemy simply idles in Patrol until it
        // detects the player (useful for spawned reinforcements that have no patrol route).
        if (waypoints == null || waypoints.Length == 0)
        {
            Debug.Log($"{name}: No waypoints assigned; idling until the player is detected.", this);
        }

        AcquirePlayer();
    }

    private void Update()
    {
        UpdateState();

        switch (state)
        {
            case State.Patrol:
                TickPatrol();
                break;
            case State.Chase:
                TickChase();
                break;
            case State.Attack:
                TickAttack();
                break;
        }
    }

    private void UpdateState()
    {
        bool canSeePlayer = CanSeePlayer();
        bool inAttackRange = IsPlayerInAttackRange();
        bool withinDetectionRange = IsPlayerWithinDetectionRange();

        SetPlayerDetected(canSeePlayer);

        switch (state)
        {
            case State.Patrol:
                // Must detect the player (radius + FOV) before anything else.
                if (canSeePlayer)
                {
                    state = State.Chase;
                }
                break;

            case State.Chase:
                // Only attack once the player has been detected and is in range.
                if (inAttackRange)
                {
                    EnterAttack();
                }
                else if (!canSeePlayer)
                {
                    state = State.Patrol;
                }
                break;

            case State.Attack:
                // Leaving the detection radius entirely returns to patrol.
                if (!withinDetectionRange)
                {
                    state = State.Patrol;
                }
                // Still nearby but out of striking distance: resume chasing.
                else if (!inAttackRange)
                {
                    state = State.Chase;
                }
                break;
        }
    }

    private void SetPlayerDetected(bool detected)
    {
        if (detected == PlayerDetected)
        {
            return;
        }

        PlayerDetected = detected;
        PlayerDetectionChanged?.Invoke(detected);
    }

    private void EnterAttack()
    {
        state = State.Attack;
        // Fire the first attack immediately, then once per interval.
        attackTimer = 0f;
        // Restart the continuous-attack timer; the kill only triggers after
        // an uninterrupted stretch in the Attack state.
        continuousAttackTime = 0f;
        // Anchor the sway around the position where the attack began.
        attackAnchor = transform.position;
        attackSwayTime = 0f;
    }

    // While attacking, the sprite sways around its anchor. Range/sight checks use
    // this stable anchor (not the swaying transform) so the attack doesn't bounce
    // states and reset its own timer.
    private Vector3 SensePosition => state == State.Attack ? attackAnchor : transform.position;

    private bool IsPlayerInAttackRange()
    {
        if (player == null)
        {
            return false;
        }

        // "In range" means we've reached our formation slot near the player.
        return Vector2.Distance(SensePosition, GoalPosition) <= attackRange;
    }

    private bool IsPlayerWithinDetectionRange()
    {
        if (player == null)
        {
            return false;
        }

        return Vector2.Distance(SensePosition, player.position) <= detectionRadius;
    }

    private bool CanSeePlayer()
    {
        if (player == null)
        {
            AcquirePlayer();
            if (player == null)
            {
                return false;
            }
        }

        Vector2 toPlayer = (Vector2)(player.position - SensePosition);
        float distance = toPlayer.magnitude;

        if (distance > detectionRadius)
        {
            return false;
        }

        // Distance 0 means we're on top of the player; treat as visible.
        if (distance > Mathf.Epsilon)
        {
            float angleToPlayer = Vector2.Angle(facingDirection, toPlayer);
            if (angleToPlayer > fieldOfViewAngle * 0.5f)
            {
                return false;
            }
        }

        // Optional line-of-sight check so walls block detection.
        if (obstacleMask.value != 0 && distance > Mathf.Epsilon)
        {
            RaycastHit2D hit = Physics2D.Raycast(SensePosition, toPlayer.normalized, distance, obstacleMask);
            if (hit.collider != null)
            {
                return false;
            }
        }

        return true;
    }

    private void TickPatrol()
    {
        // No route assigned: stay put until the player is detected.
        if (waypoints == null || waypoints.Length == 0)
        {
            return;
        }

        if (pauseTimer > 0f)
        {
            pauseTimer -= Time.deltaTime;
            return;
        }

        Transform target = waypoints[currentIndex];
        if (target == null)
        {
            Debug.LogWarning($"{name}: Waypoint at index {currentIndex} is null. Skipping.", this);
            AdvanceIndex();
            return;
        }

        if (faceMoveDirection)
        {
            FaceTowards(target.position);
        }

        transform.position = Vector3.MoveTowards(
            transform.position,
            target.position,
            moveSpeed * Time.deltaTime);

        if (Vector3.Distance(transform.position, target.position) <= arriveThreshold)
        {
            transform.position = target.position;
            pauseTimer = pauseDuration;
            AdvanceIndex();
        }
    }

    private void TickChase()
    {
        if (player == null)
        {
            return;
        }

        if (faceMoveDirection)
        {
            FaceTowards(player.position);
        }

        // Move toward this enemy's formation slot around the player, not the player
        // itself, so multiple enemies surround the target instead of overlapping.
        transform.position = Vector3.MoveTowards(
            transform.position,
            GoalPosition,
            chaseSpeed * Time.deltaTime);
    }

    private void TickAttack()
    {
        // Stop moving; just face the player and attack on an interval.
        if (player != null && faceMoveDirection)
        {
            FaceTowards(player.position);
        }

        attackTimer -= Time.deltaTime;
        if (attackTimer <= 0f)
        {
            attackTimer = attackInterval;
            Debug.Log($"{name}: Attacking player!", this);
        }

        // Track uninterrupted time spent attacking; kill the player at the threshold.
        if (!playerKilled)
        {
            continuousAttackTime += Time.deltaTime;

            // Attack animation: sway the sprite left/right around the anchor.
            attackSwayTime += Time.deltaTime;
            float offsetX = Mathf.Sin(attackSwayTime * attackSwaySpeed) * attackSwayDistance;
            transform.position = new Vector3(
                attackAnchor.x + offsetX,
                attackAnchor.y,
                attackAnchor.z);

            if (continuousAttackTime >= timeToKill)
            {
                KillPlayer();
            }
        }
        else
        {
            // Player is dead: stop the animation and settle at the anchor.
            transform.position = attackAnchor;
        }
    }

    private void KillPlayer()
    {
        playerKilled = true;

        if (playerSprite != null)
        {
            playerSprite.color = deadColor;
            Debug.Log($"{name}: Player killed after {timeToKill}s of continuous attack.", this);
        }
        else
        {
            Debug.LogWarning($"{name}: Player has no SpriteRenderer; cannot apply dead color.", this);
        }
    }

    private void AcquirePlayer()
    {
        GameObject playerObject = GameObject.FindGameObjectWithTag(playerTag);
        if (playerObject != null)
        {
            player = playerObject.transform;
            playerSprite = playerObject.GetComponent<SpriteRenderer>();
        }
    }

    private void AdvanceIndex()
    {
        if (loop)
        {
            currentIndex = (currentIndex + 1) % waypoints.Length;
            return;
        }

        // Ping-pong between the ends.
        if (waypoints.Length == 1)
        {
            currentIndex = 0;
            return;
        }

        currentIndex += direction;
        if (currentIndex >= waypoints.Length - 1 || currentIndex <= 0)
        {
            direction = -direction;
        }

        currentIndex = Mathf.Clamp(currentIndex, 0, waypoints.Length - 1);
    }

    private void FaceTowards(Vector3 targetPosition)
    {
        float deltaX = targetPosition.x - transform.position.x;
        if (Mathf.Abs(deltaX) < 0.0001f)
        {
            return;
        }

        facingDirection = deltaX < 0f ? Vector2.left : Vector2.right;

        if (spriteRenderer != null)
        {
            spriteRenderer.flipX = deltaX < 0f;
        }
    }

    private void OnDrawGizmosSelected()
    {
        DrawPatrolGizmos();
        DrawDetectionGizmos();
    }

    private void DrawPatrolGizmos()
    {
        if (waypoints == null || waypoints.Length == 0)
        {
            return;
        }

        Gizmos.color = Color.yellow;
        for (int i = 0; i < waypoints.Length; i++)
        {
            if (waypoints[i] == null)
            {
                continue;
            }

            Gizmos.DrawWireSphere(waypoints[i].position, 0.15f);

            Transform next = GetNextForGizmo(i);
            if (next != null)
            {
                Gizmos.DrawLine(waypoints[i].position, next.position);
            }
        }
    }

    private void DrawDetectionGizmos()
    {
        Vector3 origin = transform.position;

        // Detection radius.
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(origin, detectionRadius);

        // Attack range.
        Gizmos.color = new Color(1f, 0.5f, 0f);
        Gizmos.DrawWireSphere(origin, attackRange);

        // Field-of-view cone.
        DrawFieldOfViewCone(origin);
    }

    private void DrawFieldOfViewCone(Vector3 origin)
    {
        // In edit mode facingDirection isn't updated, so fall back to the sprite's facing.
        Vector2 facing = facingDirection;
        if (!Application.isPlaying)
        {
            facing = (spriteRenderer != null && spriteRenderer.flipX) ? Vector2.left : Vector2.right;
        }

        float half = fieldOfViewAngle * 0.5f;
        Gizmos.color = Color.cyan;

        // Two straight edges of the cone.
        Vector3 leftEdge = Quaternion.Euler(0f, 0f, half) * facing;
        Vector3 rightEdge = Quaternion.Euler(0f, 0f, -half) * facing;
        Gizmos.DrawLine(origin, origin + leftEdge * detectionRadius);
        Gizmos.DrawLine(origin, origin + rightEdge * detectionRadius);

        // Arc connecting the edges, sampled in small steps.
        const int segments = 24;
        Vector3 previous = origin + rightEdge * detectionRadius;
        for (int i = 1; i <= segments; i++)
        {
            float t = i / (float)segments;
            float angle = Mathf.Lerp(-half, half, t);
            Vector3 point = origin + (Vector3)(Quaternion.Euler(0f, 0f, angle) * facing) * detectionRadius;
            Gizmos.DrawLine(previous, point);
            previous = point;
        }
    }

    private Transform GetNextForGizmo(int i)
    {
        int nextIndex = loop ? (i + 1) % waypoints.Length : i + 1;
        if (nextIndex >= waypoints.Length)
        {
            return null;
        }
        return waypoints[nextIndex];
    }
}
