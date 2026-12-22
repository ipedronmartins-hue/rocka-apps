using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Unison.Socket.Abstractions;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace Zap
{
    // Transporte WebSocket do WP8.1 (MessageWebSocket), portado do MessageWebSocketTransport do Unison.
    // Entrega ao protocolo os bytes de cada mensagem WebSocket, tal como estao no fio.
    internal sealed class MessageWebSocketTransport : IWaTransport
    {
        private MessageWebSocket _socket;
        private DataWriter _writer;
        private bool _connected;
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);

        public string Name { get { return "MessageWebSocket (WP8.1)"; } }

        public bool IsConnected { get { return _connected; } }

        public bool IsOwnedByBroker { get { return false; } }

        public string SocketId { get { return string.Empty; } }

        public event Func<object, WaTransportMessageEventArgs, Task> MessageReceived;

        public event EventHandler<WaTransportClosedEventArgs> Closed;

        public async Task ConnectAsync(Uri uri, IDictionary<string, string> headers)
        {
            _socket = new MessageWebSocket();
            _socket.Control.MessageType = SocketMessageType.Binary;
            if (headers != null)
            {
                foreach (KeyValuePair<string, string> pair in headers)
                {
                    _socket.SetRequestHeader(pair.Key, pair.Value);
                }
            }
            _socket.MessageReceived += OnMessageReceived;
            _socket.Closed += OnClosed;
            await _socket.ConnectAsync(uri);
            _writer = new DataWriter(_socket.OutputStream);
            _connected = true;
        }

        public async Task SendAsync(byte[] data)
        {
            if (!_connected || _writer == null)
            {
                throw new InvalidOperationException("Transporte nao ligado");
            }
            await _sendLock.WaitAsync();
            try
            {
                _writer.WriteBytes(data ?? new byte[0]);
                await _writer.StoreAsync();
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public Task<bool> TransferToBrokerAsync(string reason, Func<string, Task> beforeTransfer)
        {
            return Task.FromResult(false);
        }

        public Task<bool> ReclaimFromBrokerAsync()
        {
            return Task.FromResult(false);
        }

        public Task CloseAsync(ushort code, string reason)
        {
            _connected = false;
            try
            {
                if (_socket != null) _socket.Close(code, reason ?? string.Empty);
            }
            catch (Exception)
            {
            }
            return Task.FromResult(true);
        }

        private async void OnMessageReceived(MessageWebSocket sender, MessageWebSocketMessageReceivedEventArgs args)
        {
            try
            {
                byte[] bytes;
                using (DataReader reader = args.GetDataReader())
                {
                    bytes = new byte[reader.UnconsumedBufferLength];
                    reader.ReadBytes(bytes);
                }
                await RaiseMessageReceivedAsync(bytes);
            }
            catch (Exception ex)
            {
                EventHandler<WaTransportClosedEventArgs> handler = Closed;
                if (handler != null)
                {
                    handler(this, new WaTransportClosedEventArgs { Code = 1006, Reason = "falha a receber do MessageWebSocket", Error = ex });
                }
            }
        }

        private void OnClosed(IWebSocket sender, WebSocketClosedEventArgs args)
        {
            _connected = false;
            EventHandler<WaTransportClosedEventArgs> handler = Closed;
            if (handler != null)
            {
                handler(this, new WaTransportClosedEventArgs { Code = args.Code, Reason = args.Reason });
            }
        }

        private async Task RaiseMessageReceivedAsync(byte[] data)
        {
            Func<object, WaTransportMessageEventArgs, Task> handler = MessageReceived;
            if (handler == null) return;
            WaTransportMessageEventArgs args = new WaTransportMessageEventArgs { Data = data };
            foreach (Delegate subscriber in handler.GetInvocationList())
            {
                Func<object, WaTransportMessageEventArgs, Task> asyncHandler = subscriber as Func<object, WaTransportMessageEventArgs, Task>;
                if (asyncHandler != null)
                {
                    await asyncHandler(this, args);
                }
            }
        }

        public void Dispose()
        {
            _connected = false;
            if (_socket != null)
            {
                _socket.MessageReceived -= OnMessageReceived;
                _socket.Closed -= OnClosed;
            }
            try { if (_writer != null) _writer.Dispose(); } catch (Exception) { }
            try { if (_socket != null) _socket.Dispose(); } catch (Exception) { }
            _writer = null;
            _socket = null;
        }
    }
}
