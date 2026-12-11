using RedRunner.Characters;
using RedRunner.Simulation;
using RedRunner.Utilities;
using UnityEngine;
using UnityStandardAssets.CrossPlatformInput;

namespace RedRunner.Networking
{
    [RequireComponent(typeof(RedCharacter))]
    public sealed partial class NetworkPlayer
    {
        [SerializeField]
        private float m_RespawnDelay = 2f;

        [SerializeField]
        private int m_MaxRepeatedTicks = 10;

        private RedCharacter m_Character;
        private NetworkGame m_Game;
        private bool m_JumpPressed;
        private bool m_RollPressed;

        public RedCharacter Character => m_Character;

        public float RespawnDelay => m_RespawnDelay;

        public int MaxRepeatedTicks => m_MaxRepeatedTicks;

        private void Awake()
        {
            m_Character = GetComponent<RedCharacter>();
            m_Game = FindFirstObjectByType<NetworkGame>();
            m_Character.BodySource = () => NetworkObject != null ? NetworkObject.Body2D : default;
            m_Character.DecidesDeath = false;
            AddGroundSensor(m_Character);
            m_Character.GroundCheck.Probe = Grounded;
        }

        public static BoxCollider2D AddGroundSensor(RedCharacter character)
        {
            GroundCheck check = character.GroundCheck;
            Collider2D probe = check.Collider2D;
            Vector2 offset = probe is BoxCollider2D box ? box.offset : probe.offset;
            Vector2 size = probe is BoxCollider2D sized ? sized.size : (Vector2)probe.bounds.size;
            var sensorObject = new GameObject("Ground Sensor");
            sensorObject.transform.SetParent(probe.transform, false);
            var sensor = sensorObject.AddComponent<BoxCollider2D>();
            sensor.isTrigger = true;
            sensor.size = new Vector2(size.x, check.RayDistance);
            sensor.offset = new Vector2(offset.x, offset.y - check.RayDistance * 0.5f);
            return sensor;
        }

        private void Update()
        {
            if (NetworkObject == null || !NetworkObject.IsOwner)
            {
                return;
            }

            m_JumpPressed |= CrossPlatformInputManager.GetButtonDown("Jump");
            m_RollPressed |= CrossPlatformInputManager.GetButtonDown("Roll");
        }

        partial void GatherInput()
        {
            bool playing = GameManager.Singleton.gameRunning;
            move = playing ? CrossPlatformInputManager.GetAxis("Horizontal") : 0f;
            jump = playing && m_JumpPressed;
            roll = playing && m_RollPressed;
            m_JumpPressed = false;
            m_RollPressed = false;
        }

        partial void FindClientLevel(ref NetworkLevel level)
        {
            level = FindFirstObjectByType<NetworkLevel>();
        }

        partial void StartedOnServer()
        {
            m_Character.CollectsItems = false;
        }

        partial void StartedOnClient()
        {
            m_Character.CollectsItems = NetworkObject.IsOwner;
            ShowLife();
            if (NetworkObject.IsOwner)
            {
                m_Game.SetLocalPlayer(this);
            }
        }

        partial void StoppedOnClient()
        {
            m_Game.ClearLocalPlayer(this);
        }

        partial void Simulated(RunnerActions actions, bool effects)
        {
            m_Character.Present(actions, Motion.Facing, effects);
        }

        partial void Died()
        {
            m_Character.Die((DeathCause)Cause);
        }

        partial void Respawned()
        {
            m_Character.Reset();
        }

        partial void LifeChanged()
        {
            ShowLife();
        }

        private void ShowLife()
        {
            if (m_Game.IsServer)
            {
                return;
            }

            if (IsDead && !m_Character.IsDead.Value)
            {
                m_Character.Die((DeathCause)Cause);
            }
            else if (!IsDead && m_Character.IsDead.Value)
            {
                m_Character.Reset();
            }
        }
    }
}
