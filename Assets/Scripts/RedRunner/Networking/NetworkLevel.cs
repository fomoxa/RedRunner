using System;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;
using Generated;
using RedRunner.Networking.Models;
using RedRunner.Simulation;

namespace RedRunner.Networking
{
    [NetworkStateModel("LevelState")]
    public sealed partial class NetworkLevel : NetworkBehaviour
    {
        [NetworkState(OnChanged = nameof(OnSeedChanged))]
        private uint seed;

        private TimeManager m_Time;
        private BuiltLevel m_Built;

        public uint Seed => seed;

        public LevelCatalogue Catalogue { get; set; }

        public ILevelPhysics LevelPhysics { get; set; }

        public BuiltLevel Built => m_Built;

        public static LevelCatalogue Read(byte[] bytes)
        {
            var catalogue = new LevelCatalogue();
            LevelCatalogueNetAdapter.Instance.Decode(bytes, ref catalogue);
            return catalogue;
        }

        public override void OnStartServer()
        {
            seed = (uint)new Random().Next(1, int.MaxValue);
            Log.Info($"[RedRunner] level seed {seed}");
            Build();
            NetworkManager.ServerManager.OnRemoteConnectionState += SpawnPlayer;
        }

        public override void OnStopServer()
        {
            NetworkManager.ServerManager.OnRemoteConnectionState -= SpawnPlayer;
        }

        public override void OnStartClient()
        {
            Build();
        }

        private void OnSeedChanged(uint previous, uint current) => Build();

        private void Build()
        {
            if (seed == 0 || m_Built != null)
            {
                return;
            }

            BuildingLevel();
            m_Built = BuiltLevel.Build(Catalogue, (int)seed, (float)NetworkManager.TimeManager.TickDelta, LevelPhysics);
            LevelBuilt();
            m_Time = NetworkManager.TimeManager;
            m_Time.OnPreTick += MoveLevel;
        }

        private void StopMoving()
        {
            if (m_Time != null)
            {
                m_Time.OnPreTick -= MoveLevel;
                m_Time = null;
            }
        }

        private void MoveLevel()
        {
            uint tick = m_Time.PredictionTick;
            m_Built.Move(tick);
            LevelMoved(tick, (float)m_Time.TickDelta);
        }

        private void SpawnPlayer(ConnectionStateArgs args)
        {
            if (args.State != ConnectionState.Started)
            {
                return;
            }

            CataloguePlayer player = Catalogue.Player;
            var at = new System.Numerics.Vector3(player.SpawnX, player.SpawnY, 0f);
            NetworkObject spawned = NetworkManager.Prefabs.Take(FomoxaPrefabs.RedRunnerId, at, System.Numerics.Quaternion.Identity);
            NetworkManager.ServerManager.Spawn(spawned, args.PeerId);
            Log.Info(FormattableString.Invariant($"[RedRunner] spawned a player for peer {args.PeerId} at ({player.SpawnX:F2}, {player.SpawnY:F2})"));
        }

        partial void BuildingLevel();

        partial void LevelBuilt();

        partial void LevelMoved(uint tick, float tickDelta);
    }
}
