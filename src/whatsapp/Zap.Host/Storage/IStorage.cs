using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace Zap.Host.Storage
{
    /// <summary>
    /// Onde a aplicacao guarda texto. A biblioteca nao conhece Windows.Storage: o telemovel traz uma
    /// implementacao sobre a pasta local, o PC outra, e os testes uma em memoria.
    /// Os nomes sao simples (letras, numeros, '.', '-', '_') para servirem em qualquer sistema de ficheiros.
    /// </summary>
    public interface IStorage
    {
        /// <summary>O texto guardado, ou null se nao existir.</summary>
        Task<string> ReadTextAsync(string name);

        /// <summary>Substitui o conteudo de forma tao atomica quanto o sistema deixar.</summary>
        Task WriteTextAsync(string name, string text);

        Task DeleteAsync(string name);

        /// <summary>Nomes que comecam por <paramref name="prefix"/>.</summary>
        Task<IList<string>> ListAsync(string prefix);
    }

    /// <summary>Codifica texto arbitrario (JIDs, ids) em nomes seguros, de forma reversivel.</summary>
    public static class NameCodec
    {
        public static string Encode(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        public static string Decode(string encoded)
        {
            string s = (encoded ?? string.Empty).Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
            }
            return Encoding.UTF8.GetString(Convert.FromBase64String(s));
        }
    }
}
