// Adaptacoes de compatibilidade para netstandard1.2 (Windows Phone 8.1).
// Ficam no espaco de nomes global para serem visiveis em todos os ficheiros.
// Cada assembly precisa da sua copia (internal).
internal static class EncodingCompatExtensions
{
    public static string GetString(this System.Text.Encoding encoding, byte[] bytes)
    {
        return encoding.GetString(bytes, 0, bytes.Length);
    }
}

internal static class TaskEx
{
    public static readonly System.Threading.Tasks.Task CompletedTask = System.Threading.Tasks.Task.FromResult(true);
}
