using BenchmarkDotNet.Attributes;
using Entitas;

namespace Entitas.Benchmarks
{
    /// A context with as many component types as a big game (Meat Grinder's has 970), whose
    /// entities hold a dozen components each, spread over the indices: what making new entities
    /// costs and allocates, and what reading their components costs.
    [Config(typeof(FastConfig))]
    public class ManyComponentTypesBenchmarks
    {
        const int TotalComponents = 970;
        const int Entities = 1_000;
        const int Reads = 100;

        static readonly int[] Indices = { 3, 17, 40, 41, 96, 210, 211, 380, 512, 640, 801, 960 };

        Context<Entity> _ctx;
        Entity[] _entities;

        [Benchmark]
        public void CreateNewEntities()
        {
            var ctx = new Context<Entity>(TotalComponents, () => new Entity());
            for (var i = 0; i < Entities; i++)
            {
                var e = ctx.CreateEntity();
                for (var c = 0; c < Indices.Length; c++)
                    e.AddComponent(Indices[c], new HealthComponent());
            }
        }

        [GlobalSetup(Target = nameof(ReadComponents))]
        public void SetupReads()
        {
            _ctx = new Context<Entity>(TotalComponents, () => new Entity());
            _entities = new Entity[Entities];
            for (var i = 0; i < Entities; i++)
            {
                var e = _ctx.CreateEntity();
                for (var c = 0; c < Indices.Length; c++)
                    e.AddComponent(Indices[c], new HealthComponent());
                _entities[i] = e;
            }
        }

        [Benchmark]
        public int ReadComponents()
        {
            var found = 0;
            for (var r = 0; r < Reads; r++)
            {
                for (var i = 0; i < _entities.Length; i++)
                {
                    var e = _entities[i];
                    if (e.HasComponent(210) && !e.HasComponent(300))
                        found += ((HealthComponent)e.GetComponent(640)).Value + 1;
                }
            }

            return found;
        }
    }
}
