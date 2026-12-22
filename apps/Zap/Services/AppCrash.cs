using System;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Xaml;

namespace WpCommon
{
    // Registo de falhas partilhado pelas apps: qualquer erro nao tratado fica escrito em crash.log (pasta da app) com a causa
    // completa, e a app continua a correr em vez de fechar. O relatorio do sistema vem vazio neste telemovel, por isso e o unico
    // sitio onde a causa fica. Ver as ultimas linhas com AppCrash.ReadTailAsync (a Zap mostra-as no diagnostico).
    public static class AppCrash
    {
        private const string FileName = "crash.log";
        private const int MaxBytes = 120000;

        /// <summary>Contexto extra a juntar a cada falha (por exemplo, as ultimas linhas do registo da app).</summary>
        public static Func<string> Extra;

        public static void Hook(Application app)
        {
            app.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Write("excecao nao tratada", e.Exception, e.Message);
                e.Handled = true;   // a app segue em frente; o erro ficou registado
            };

            TaskScheduler.UnobservedTaskException += delegate(object sender, UnobservedTaskExceptionEventArgs e)
            {
                Write("tarefa sem observador", e.Exception, null);
                e.SetObserved();
            };
        }

        public static void Write(string kind, Exception ex, string message)
        {
            try
            {
                string context = null;
                try { if (Extra != null) context = Extra(); } catch (Exception) { }

                string text = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + kind + "\r\n"
                    + (ex != null ? ex.ToString() : (message ?? string.Empty)) + "\r\n"
                    + (string.IsNullOrEmpty(context) ? string.Empty : "--- contexto ---\r\n" + context + "\r\n")
                    + "==========\r\n";

                Task.Run(async delegate
                {
                    StorageFile file = await ApplicationData.Current.LocalFolder.CreateFileAsync(FileName, CreationCollisionOption.OpenIfExists);
                    string old = await FileIO.ReadTextAsync(file);
                    if (old.Length > MaxBytes) old = old.Substring(old.Length - MaxBytes / 2);   // fica so a metade mais recente
                    await FileIO.WriteTextAsync(file, old + text);
                }).Wait(2000);
            }
            catch (Exception)
            {
                // um registo de falhas nunca pode causar outra falha
            }
        }

        public static async Task<string> ReadTailAsync(int chars)
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(FileName);
                string text = await FileIO.ReadTextAsync(file);
                return text.Length <= chars ? text : text.Substring(text.Length - chars);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        public static async Task ClearAsync()
        {
            try
            {
                StorageFile file = await ApplicationData.Current.LocalFolder.GetFileAsync(FileName);
                await file.DeleteAsync();
            }
            catch (Exception)
            {
            }
        }
    }
}
