using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Zap.Host.Storage
{
    /// <summary>Armazenamento em memoria, para testes.</summary>
    public sealed class MemoryStorage : IStorage
    {
        private readonly ConcurrentDictionary<string, string> _files = new ConcurrentDictionary<string, string>();

        public int Count { get { return _files.Count; } }

        public Task<string> ReadTextAsync(string name)
        {
            string value;
            return Task.FromResult(_files.TryGetValue(name, out value) ? value : null);
        }

        public Task WriteTextAsync(string name, string text)
        {
            _files[name] = text;
            return Task.FromResult(true);
        }

        public Task DeleteAsync(string name)
        {
            string ignored;
            _files.TryRemove(name, out ignored);
            return Task.FromResult(true);
        }

        public Task<IList<string>> ListAsync(string prefix)
        {
            IList<string> names = _files.Keys.Where(k => k.StartsWith(prefix, System.StringComparison.Ordinal)).ToList();
            return Task.FromResult(names);
        }

        /// <summary>Para os testes verem o que ficou realmente "no disco".</summary>
        public string Peek(string name)
        {
            string value;
            return _files.TryGetValue(name, out value) ? value : null;
        }
    }
}
