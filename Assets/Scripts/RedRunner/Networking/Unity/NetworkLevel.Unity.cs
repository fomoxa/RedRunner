using System;
using System.Collections.Generic;
using System.Linq;
using Fomoxa.Networking;
using Fomoxa.Networking.Rapier;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity;
using Fomoxa.Unity.Rapier;
using RedRunner.Collectables;
using RedRunner.Enemies;
using RedRunner.Simulation;
using RedRunner.TerrainGeneration;
using RedRunner.Utilities;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RedRunner.Networking
{
    public sealed partial class NetworkLevel
    {
        private const string GroundName = "Ground";

        [SerializeField]
        private TerrainGenerator m_Generator;

        [SerializeField]
        private TextAsset m_Catalogue;

        private PathFollower[] m_Followers = new PathFollower[0];

        public TerrainGenerator Generator => m_Generator;

        public PathFollower[] Followers => m_Followers;

        private void Awake()
        {
            Catalogue = Read(m_Catalogue.bytes);
        }

        private void OnDestroy()
        {
            StopMoving();
        }

        public static void PrepareFollowers(GameObject block)
        {
            foreach (PathFollower follower in block.GetComponentsInChildren<PathFollower>())
            {
                if (!follower.TryGetComponent(out Rigidbody2D _))
                {
                    follower.gameObject.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
                }
            }
        }

        public static void StaticSources(GameObject block, List<Collider2D> into)
        {
            BodyDescriptions.StaticColliders2D(block, into);
            into.RemoveAll(source => source.GetComponentInParent<Collectable>() != null);
        }

        public static List<Rigidbody2D> BodyRoots(GameObject block) =>
            block.GetComponentsInChildren<Rigidbody2D>()
                .Where(rigidbody => rigidbody.bodyType != RigidbodyType2D.Dynamic && rigidbody.GetComponentInParent<Collectable>() == null)
                .ToList();

        public static Surface SurfaceOfSource(Collider2D source)
        {
            switch (source.GetComponentInParent<Enemy>())
            {
                case Water _:
                    return Surface.Water;
                case Saw _:
                    return Surface.Saw;
                case Spike _:
                    return Surface.Spike;
                case Mace _:
                    return Surface.Mace;
            }

            return source.gameObject.layer == LayerMask.NameToLayer(GroundName) && source.CompareTag(GroundName) ? Surface.Ground : Surface.None;
        }

        partial void BuildingLevel()
        {
            if (!m_Generator.IsBuilt)
            {
                m_Generator.Build((int)seed);
            }

            m_Followers = FindObjectsByType<PathFollower>(FindObjectsSortMode.None);
            if (!NetworkManager.TryGetComponent(out RapierPhysics rapier))
            {
                throw new InvalidOperationException("the online game runs on RapierPhysics; add it to the Network Manager");
            }

            Scene scene = gameObject.scene;
            LevelPhysics = new RapierLevelPhysics(rapier, scene, InstanceOf(scene));
        }

        partial void LevelBuilt()
        {
            Block[] blocks = FindObjectsByType<Block>(FindObjectsSortMode.None).OrderBy(block => block.transform.position.x).ToArray();
            foreach (LevelMover mover in m_Built.Movers)
            {
                if (mover.Cycle.Count == 0 || mover.Block >= blocks.Length)
                {
                    continue;
                }

                List<Rigidbody2D> roots = BodyRoots(blocks[mover.Block].gameObject);
                if (mover.Body < roots.Count && roots[mover.Body].TryGetComponent(out PathFollower follower))
                {
                    LevelMover driven = mover;
                    follower.Drive(tick =>
                    {
                        System.Numerics.Vector3 position = driven.PositionAt(tick);
                        return new Vector3(position.X, position.Y, position.Z);
                    }, mover.Cycle.Count);
                }
            }
        }

        partial void LevelMoved(uint tick, float tickDelta)
        {
            foreach (PathFollower follower in m_Followers)
            {
                follower.FollowTick(tick, tickDelta);
            }
        }

        private NetworkScene InstanceOf(Scene scene)
        {
            if (NetworkManager.ServerManager.Scenes.TryGetNetworkScene(scene, out NetworkScene instance))
            {
                return instance;
            }

            return NetworkManager.ClientManager.Scenes.TryGetNetworkScene(scene, out instance) ? instance : default;
        }

        private sealed class RapierLevelPhysics : ILevelPhysics
        {
            private readonly RapierPhysics rapier;
            private readonly Scene scene;
            private readonly NetworkScene instance;

            public RapierLevelPhysics(RapierPhysics rapier, Scene scene, NetworkScene instance)
            {
                this.rapier = rapier;
                this.scene = scene;
                this.instance = instance;
            }

            public RapierWorld2D World => rapier.Scenes.WorldOf2D(instance);

            public StaticGroup AddStatics(IReadOnlyList<ColliderDesc2D> colliders) => rapier.AddStatic2D(scene, colliders);

            public PhysicsBody2D AddBody(in BodyDesc2D body) => rapier.AddBody2D(scene, body);
        }
    }
}
