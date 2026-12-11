using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking;
using Fomoxa.Networking.Rapier;
using Fomoxa.Networking.Simulation;
using RedRunner.Networking.Models;
using RedRunner.Simulation;

namespace RedRunner.Networking
{
    public enum PlayerDeath : byte
    {
        Fall,
        Saw,
        Spike,
        Water,
        Mace,
    }

    [NetworkStateModel("PlayerState")]
    [NetworkInputModel("PlayerInput")]
    [NetworkReconcileModel("PlayerMotion")]
    public sealed partial class NetworkPlayer : NetworkBehaviour
    {
        private const float PositionTolerance = 0.01f;
        private const float VelocityTolerance = 0.05f;

        [NetworkState(OnChanged = nameof(OnDeathChanged))]
        private bool dead;

        [NetworkState(OnChanged = nameof(OnCauseChanged))]
        private byte cause;

        [NetworkInput]
        private float move;

        [NetworkInput]
        private bool jump;

        [NetworkInput]
        private bool roll;

        [NetworkReconcile(Tolerance = PositionTolerance)]
        private float x;

        [NetworkReconcile(Tolerance = PositionTolerance)]
        private float y;

        [NetworkReconcile(Tolerance = VelocityTolerance)]
        private float velocityX;

        [NetworkReconcile(Tolerance = VelocityTolerance)]
        private float velocityY;

        [NetworkReconcile(Tolerance = VelocityTolerance)]
        private float runSmoothVelocity;

        private readonly RunnerMotion m_Motion = new RunnerMotion();
        private readonly List<RapierCollider> m_Touching = new List<RapierCollider>();
        private readonly List<NetworkLevel> m_Levels = new List<NetworkLevel>();
        private NetworkLevel m_Level;
        private uint m_RespawnTick;
        private bool m_Held;
        private Vector2 m_HeldAt;

        public bool IsDead => dead;

        public PlayerDeath Cause => (PlayerDeath)cause;

        public RunnerMotion Motion => m_Motion;

        public override void OnStartServer()
        {
            NetworkManager.TimeManager.OnTick += ServerTick;
            StartedOnServer();
        }

        public override void OnStopServer()
        {
            NetworkManager.TimeManager.OnTick -= ServerTick;
        }

        public override void OnStartClient()
        {
            StartedOnClient();
        }

        public override void OnStopClient()
        {
            StoppedOnClient();
        }

        protected override void OnGatherInput() => GatherInput();

        protected override void OnApplyInput(InputContext context)
        {
            PhysicsBody2D body = NetworkObject.PhysicsBody2D;
            if (!body.IsValid || !TryGetLevel(out CataloguePlayer player))
            {
                return;
            }

            float tickDelta = (float)NetworkManager.TimeManager.TickDelta;
            bool fresh = !context.Repeated;
            float axis = context.RepeatedTicks > player.MaxRepeatedTicks ? 0f : move;
            bool jumping = fresh && jump;
            RunnerActions actions = m_Motion.Simulate(body, SettingsOf(player), axis, jumping, fresh && roll, jumping && Grounded(), dead, tickDelta);
            if (!dead)
            {
                Vector3 scale = NetworkObject.LocalScale;
                scale.X = m_Motion.Facing;
                NetworkObject.LocalScale = scale;
            }

            Simulated(actions, !context.Replaying);
            HoldWhileDead();
        }

        protected override void OnCaptureState()
        {
            BodyState2D state = NetworkObject.PhysicsBody2D.State;
            x = state.Position.X;
            y = state.Position.Y;
            velocityX = state.Velocity.X;
            velocityY = state.Velocity.Y;
            runSmoothVelocity = m_Motion.RunSmoothVelocity;
        }

        protected override void OnRestoreState()
        {
            PhysicsBody2D body = NetworkObject.PhysicsBody2D;
            BodyState2D state = body.State;
            state.Position = new Vector2(x, y);
            state.Velocity = new Vector2(velocityX, velocityY);
            body.State = state;
            m_Motion.RunSmoothVelocity = runSmoothVelocity;
        }

        private bool Grounded() =>
            TryGetWorld(out RapierWorld2D world, out BodyHandle body, out CataloguePlayer player)
            && RunnerContacts.Grounded(world, body, (int)player.SensorIndex, m_Level.Built, m_Touching);

        private bool TryGetLevel(out CataloguePlayer player)
        {
            if (m_Level == null)
            {
                m_Levels.Clear();
                NetworkManager.FindBehaviours(m_Levels);
                m_Level = m_Levels.Count > 0 ? m_Levels[0] : null;
                if (m_Level == null)
                {
                    FindClientLevel(ref m_Level);
                }
            }

            player = m_Level?.Catalogue?.Player;
            return player != null;
        }

        private bool TryGetWorld(out RapierWorld2D world, out BodyHandle body, out CataloguePlayer player)
        {
            PhysicsBody2D physicsBody = NetworkObject != null ? NetworkObject.PhysicsBody2D : default;
            world = NetworkObject != null ? NetworkObject.PhysicsWorld2D as RapierWorld2D : null;
            body = physicsBody.Handle;
            return TryGetLevel(out player) && m_Level.Built != null && world != null && physicsBody.IsValid;
        }

        private void ServerTick()
        {
            TimeManager time = NetworkManager.TimeManager;
            if (dead)
            {
                if (time.Tick >= m_RespawnTick)
                {
                    Respawn();
                }

                return;
            }

            if (!TryGetLevel(out CataloguePlayer player))
            {
                return;
            }

            PhysicsBody2D physicsBody = NetworkObject.PhysicsBody2D;
            if (TryGetWorld(out RapierWorld2D world, out BodyHandle body, out _))
            {
                float bottom = physicsBody.Position.Y + player.BottomOffset;
                Die(DeathOf(RunnerContacts.Hazard(world, body, player.Body.Colliders.Count, bottom, m_Level.Built, m_Touching)));
            }

            HoldWhileDead();
            if (!dead && physicsBody.IsValid && physicsBody.Position.Y < 0f)
            {
                Die(PlayerDeath.Fall);
            }

            if (dead)
            {
                m_RespawnTick = time.Tick + (uint)Math.Ceiling(player.RespawnDelay * time.TickRate);
                Log.Info($"[RedRunner] player {NetworkObject.OwnerId} died: {Cause}");
                Died();
            }
            else if (m_Level.Built != null && physicsBody.IsValid && physicsBody.Position.X >= m_Level.Built.EndX)
            {
                Log.Info($"[RedRunner] player {NetworkObject.OwnerId} reached the end block");
                Respawn();
            }
        }

        private void Die(PlayerDeath? death)
        {
            if (!dead && death.HasValue)
            {
                dead = true;
                cause = (byte)death.Value;
            }
        }

        private void HoldWhileDead()
        {
            PhysicsBody2D body = NetworkObject.PhysicsBody2D;
            if (!body.IsValid)
            {
                return;
            }

            if (!dead)
            {
                m_Held = false;
                return;
            }

            if (!m_Held)
            {
                m_Held = true;
                m_HeldAt = body.Position;
            }

            body.State = new BodyState2D { Position = m_HeldAt, Rotation = body.Rotation };
        }

        private void Respawn()
        {
            if (!TryGetLevel(out CataloguePlayer player))
            {
                return;
            }

            var spawn = new Vector2(player.SpawnX, player.SpawnY);
            dead = false;
            cause = 0;
            m_Held = false;
            m_Motion.Facing = 1;
            m_Motion.RunSmoothVelocity = 0f;
            PhysicsBody2D body = NetworkObject.PhysicsBody2D;
            BodyState2D state = body.State;
            state.Position = spawn;
            state.Velocity = Vector2.Zero;
            body.State = state;
            NetworkObject.Position = new Vector3(spawn.X, spawn.Y, NetworkObject.Position.Z);
            NetworkObject.LocalScale = new Vector3(1f, NetworkObject.LocalScale.Y, NetworkObject.LocalScale.Z);
            GetBehaviour<NetworkTransform>().Teleport();
            Respawned();
        }

        private void OnDeathChanged(bool previous, bool current) => LifeChanged();

        private void OnCauseChanged(byte previous, byte current) => LifeChanged();

        private static RunnerSettings SettingsOf(CataloguePlayer player) =>
            new RunnerSettings(player.RunSpeed, player.MaxRunSpeed, player.RunSmoothTime, player.JumpStrength, player.RollForce);

        private static PlayerDeath? DeathOf(Surface hazard)
        {
            switch (hazard)
            {
                case Surface.Water:
                    return PlayerDeath.Water;
                case Surface.Saw:
                    return PlayerDeath.Saw;
                case Surface.Spike:
                    return PlayerDeath.Spike;
                case Surface.Mace:
                    return PlayerDeath.Mace;
                default:
                    return null;
            }
        }

        partial void GatherInput();

        partial void FindClientLevel(ref NetworkLevel level);

        partial void StartedOnServer();

        partial void StartedOnClient();

        partial void StoppedOnClient();

        partial void Simulated(RunnerActions actions, bool effects);

        partial void Died();

        partial void Respawned();

        partial void LifeChanged();
    }
}
