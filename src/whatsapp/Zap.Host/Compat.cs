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

internal static class DateTimeOffsetCompat
{
    private static readonly System.DateTime Epoch = new System.DateTime(1970, 1, 1, 0, 0, 0, System.DateTimeKind.Utc);

    public static long ToUnixTimeSeconds(this System.DateTimeOffset value)
    {
        return (long)System.Math.Floor((value.UtcDateTime - Epoch).TotalSeconds);
    }

    public static long ToUnixTimeMilliseconds(this System.DateTimeOffset value)
    {
        return (long)System.Math.Floor((value.UtcDateTime - Epoch).TotalMilliseconds);
    }
}

internal static class ListCompat
{
    public static System.Collections.ObjectModel.ReadOnlyCollection<T> AsReadOnly<T>(this System.Collections.Generic.List<T> list)
    {
        return new System.Collections.ObjectModel.ReadOnlyCollection<T>(list);
    }
}

internal static class ArrayEx
{
    public static T[] Empty<T>()
    {
        return EmptyHolder<T>.Value;
    }

    private static class EmptyHolder<T>
    {
        public static readonly T[] Value = new T[0];
    }
}

/// <summary>
/// Equivale a TaskCompletionSource criada com TaskCreationOptions.RunContinuationsAsynchronously
/// (que nao existe em netstandard1.2): a conclusao propaga-se a partir da thread pool, para quem
/// espera nao continuar dentro do ciclo que leu a resposta. O resultado booleano de Try* indica
/// se esta chamada foi a que concluiu a tarefa.
/// </summary>
internal sealed class AsyncCompletionSource<T>
{
    private readonly System.Threading.Tasks.TaskCompletionSource<T> _inner = new System.Threading.Tasks.TaskCompletionSource<T>();
    private int _completed;

    public System.Threading.Tasks.Task<T> Task { get { return _inner.Task; } }

    public bool TrySetResult(T result)
    {
        if (!Claim()) return false;
        System.Threading.Tasks.Task.Run(() => _inner.SetResult(result));
        return true;
    }

    public bool TrySetException(System.Exception exception)
    {
        if (!Claim()) return false;
        System.Threading.Tasks.Task.Run(() => _inner.SetException(exception));
        return true;
    }

    public bool TrySetCanceled()
    {
        if (!Claim()) return false;
        System.Threading.Tasks.Task.Run(() => _inner.SetCanceled());
        return true;
    }

    private bool Claim()
    {
        return System.Threading.Interlocked.CompareExchange(ref _completed, 1, 0) == 0;
    }
}
