using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Rapier;
using Fomoxa.Networking.Simulation;
using Generated;
using RedRunner.Networking;
using RedRunner.Networking.Models;
using RedRunner.Simulation;

namespace RedRunner.Server
{
    public static class Program
    {
        private const int TickRate = 50;
        private const int PathEvery = 10;

        public static int Main(string[] args)
        {
            ServerRunnerOptions options = ServerRunnerOptions.Parse(args);
            LevelCatalogue catalogue = NetworkLevel.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "LevelCatalogue.bytes")));
            using (var physics = new RapierScenes(new Vector3(0f, -9.81f, 0f)))
            {
                options.Registry = new FomoxaRegistry();
                FomoxaAdapters.RegisterAll(options.Registry);
                options.Settings = new NetworkSettings { TickRate = TickRate, PhysicsBackend = PhysicsBackend.Rapier };
                options.Physics = physics;
                options.BootScenes = new[] { FomoxaScenes.PlayId };
                var runner = new ServerRunner(options);
                NetworkManager manager = runner.NetworkManager;
                manager.Prefabs.Register(
                    FomoxaPrefabs.RedRunnerId,
                    FomoxaPrefabs.RedRunnerFingerprint,
                    () => new NetworkBehaviour[] { new NetworkTransform(syncRotation: false, syncScale: true), new NetworkPlayer() },
                    new PrefabOptions { Bodies = new PrefabBodies(body2D: PlayerBody(catalogue.Player)) });
                manager.Prefabs.RegisterSceneBehaviour(() => new NetworkLevel { Catalogue = catalogue, LevelPhysics = new ConsoleLevelPhysics(physics) });
                if (options.Remaining.Contains("-log-paths"))
                {
                    LogPaths(manager);
                }

                return runner.Run();
            }
        }

        private static BodyDesc2D PlayerBody(CataloguePlayer player)
        {
            var placed = new SceneFileObject
            {
                Pose = new SceneFilePose { RotationW = 1f, ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f },
                Body2D = player.Body,
            };
            SceneFileGeometry.TryGetBody2D(placed, out BodyDesc2D body);
            return body;
        }

        private static void LogPaths(NetworkManager manager)
        {
            var levels = new List<NetworkLevel>();
            LevelMover? first = null;
            manager.TimeManager.OnTick += () =>
            {
                uint tick = manager.TimeManager.PredictionTick;
                if (tick % PathEvery != 0)
                {
                    return;
                }

                if (first == null)
                {
                    levels.Clear();
                    manager.FindBehaviours(levels);
                    first = levels.FirstOrDefault()?.Built?.Movers
                        .Where(mover => mover.Cycle.Count > 1)
                        .OrderBy(mover => mover.PositionAt(0).X)
                        .ThenBy(mover => mover.PositionAt(0).Y)
                        .Select(mover => (LevelMover?)mover)
                        .FirstOrDefault();
                    if (first == null)
                    {
                        return;
                    }
                }

                Vector3 position = first.Value.PositionAt(tick);
                manager.Log.Info(FormattableString.Invariant($"PORT-PATH {tick} {position.X:F3} {position.Y:F3}"));
            };
        }

        private sealed class ConsoleLevelPhysics : ILevelPhysics
        {
            private static readonly NetworkScene PlayScene = default;
            private readonly RapierScenes physics;

            public ConsoleLevelPhysics(RapierScenes physics)
            {
                this.physics = physics;
            }

            public RapierWorld2D World => physics.WorldOf2D(PlayScene);

            public StaticGroup AddStatics(IReadOnlyList<ColliderDesc2D> colliders) => physics.AddStatic2D(PlayScene, colliders);

            public PhysicsBody2D AddBody(in BodyDesc2D body) => physics.AddBody2D(PlayScene, body);
        }
    }
}
