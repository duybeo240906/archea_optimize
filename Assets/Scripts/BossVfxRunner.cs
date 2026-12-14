using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Plays a pixelfx sprite-sheet one-shot, travelling wave, or falling boulder.
    /// In NGO Multiplayer, Host sets isServerAuthority = true (computes hits for all alive players once per player),
    /// while Clients set isServerAuthority = false (visual-only playback, zero duplicate damage).
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class BossVfxRunner : MonoBehaviour
    {
        public Sprite[] frames;
        public float fps = 20f;
        public int damage = 1;
        public float knockbackScale = 1.15f;
        public LayerMask playerLayer;
        public bool isServerAuthority = true;

        [Header("Timed Hitbox (relative to sprite anchor)")]
        public bool dealDamage = true;
        public float hitStartTime = 0.25f;
        public float hitEndTime = 0.78f;
        public Vector2 hitOffset = new Vector2(0f, 1.5f);
        public Vector2 hitSize = new Vector2(1.8f, 3.0f);

        [Header("Travelling Wave Mode")]
        public bool isTravellingWave;
        public float waveSpeed = 12f;
        public int waveDir = 1;
        public float minArenaX = -9999f;
        public float maxArenaX = 9999f;
        public float waveLifetime = 1.6f;

        [Header("Falling Boulder Mode")]
        public bool isFallingRock;
        public float fallSpeed = 14f;
        public float groundY;
        public Sprite fallingRockSprite;
        public Sprite[] impactFrames;

        private SpriteRenderer _sr;
        private float _elapsed;
        private bool _impacted;
        private bool _dissolving;
        private float _dissolveStart;
        private readonly HashSet<PlayerController> _hitPlayers = new HashSet<PlayerController>();

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
            if (playerLayer.value == 0) playerLayer = LayerMask.GetMask("Player");
        }

        private void Start()
        {
            if (isFallingRock && fallingRockSprite != null)
            {
                _sr.sprite = fallingRockSprite;
            }
            else if (frames != null && frames.Length > 0)
            {
                _sr.sprite = frames[0];
            }
            if (isTravellingWave)
            {
                _sr.flipX = waveDir < 0;
            }
        }

        private void Update()
        {
            if (isFallingRock && !_impacted)
            {
                UpdateFallingRock();
                return;
            }

            _elapsed += Time.deltaTime;

            if (isTravellingWave)
            {
                UpdateTravellingWave();
                return;
            }

            if (frames == null || frames.Length == 0)
            {
                Destroy(gameObject);
                return;
            }

            int idx = Mathf.FloorToInt(_elapsed * fps);
            if (idx >= frames.Length)
            {
                Destroy(gameObject);
                return;
            }
            _sr.sprite = frames[idx];

            if (isServerAuthority && dealDamage && _elapsed >= hitStartTime && _elapsed <= hitEndTime)
                CheckPlayerHit();
        }

        private void UpdateTravellingWave()
        {
            if (frames == null || frames.Length == 0)
            {
                Destroy(gameObject);
                return;
            }

            if (!_dissolving)
            {
                transform.position += Vector3.right * (waveDir * waveSpeed * Time.deltaTime);

                int rawIdx = Mathf.FloorToInt(_elapsed * fps);
                int idx = rawIdx < 5 ? rawIdx : 4 + ((rawIdx - 4) % Mathf.Max(1, Mathf.Min(8, frames.Length - 6)));
                _sr.sprite = frames[Mathf.Clamp(idx, 0, frames.Length - 1)];

                if (isServerAuthority && dealDamage && _elapsed >= hitStartTime)
                    CheckPlayerHit();

                if (_elapsed >= waveLifetime || transform.position.x <= minArenaX || transform.position.x >= maxArenaX)
                {
                    _dissolving = true;
                    _dissolveStart = _elapsed;
                }
            }
            else
            {
                int tailStart = Mathf.Max(0, frames.Length - 6);
                int idx = tailStart + Mathf.FloorToInt((_elapsed - _dissolveStart) * fps);
                if (idx >= frames.Length)
                {
                    Destroy(gameObject);
                    return;
                }
                _sr.sprite = frames[idx];
            }
        }

        private void UpdateFallingRock()
        {
            transform.position += Vector3.down * (fallSpeed * Time.deltaTime);
            transform.Rotate(0f, 0f, 240f * Time.deltaTime);

            if (isServerAuthority && dealDamage)
                CheckPlayerHit();

            if (transform.position.y <= groundY)
            {
                _impacted = true;
                transform.position = new Vector3(transform.position.x, groundY, transform.position.z);
                transform.rotation = Quaternion.identity;
                frames = impactFrames;
                _elapsed = 0f;
                hitStartTime = 0f;
                hitEndTime = 0.22f;
                hitOffset = new Vector2(0f, 0.8f);
                hitSize = new Vector2(2.2f, 1.5f);
                CameraShake2D.Shake(0.14f, 0.12f);
                if (frames != null && frames.Length > 0) _sr.sprite = frames[0];
            }
        }

        private void CheckPlayerHit()
        {
            Vector2 center = (Vector2)transform.position + new Vector2(hitOffset.x * (isTravellingWave ? waveDir : 1f), hitOffset.y);
            var hits = Physics2D.OverlapBoxAll(center, hitSize, 0f, playerLayer);
            for (int i = 0; i < hits.Length; i++)
            {
                var pc = hits[i].GetComponentInParent<PlayerController>();
                if (pc == null || pc.IsIncapacitated || _hitPlayers.Contains(pc)) continue;
                _hitPlayers.Add(pc);
                pc.TakeDamage(damage, transform.position, knockbackScale);
            }
        }
    }
}
