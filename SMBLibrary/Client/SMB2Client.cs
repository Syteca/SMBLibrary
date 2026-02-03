/* Copyright (C) 2017-2025 Tal Aloni <tal.aloni.il@gmail.com>. All rights reserved.
 * Copyright (C) 2026 Syteca. All rights reserved.
 *
 * You can redistribute this program and/or modify it under the terms of
 * the GNU Lesser Public License as published by the Free Software Foundation,
 * either version 3 of the License, or (at your option) any later version.
 */

#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.IO.Pipelines;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using SMBLibrary.Client.Authentication;
using SMBLibrary.NetBios;
using SMBLibrary.SMB2;
using SMBLibrary.Utilities.ByteUtils;
using SMBLibrary.Utilities.Threading;

namespace SMBLibrary.Client
{
    public class SMB2Client : ISMBClientAsync
    {
        /// <summary>
        /// Connection state machine for clear lifecycle management
        /// </summary>
        private enum ConnectionState
        {
            Disconnected,
            Connecting,
            Connected,
            LoggedIn,
            Disconnecting,
            Disposed
        }

        /// <summary>
        /// Dedicated credit management with thread-safe operations
        /// </summary>
        private sealed class CreditManager
        {
            private readonly object _lock = new();
            private ushort _available = 1;
            private const ushort DesiredCredits = 16;

            public bool TryConsume(ushort credits, out ushort grant)
            {
                lock (_lock)
                {
                    if (_available < credits)
                    {
                        grant = 0;
                        return false;
                    }
                    _available -= credits;
                    grant = _available < DesiredCredits ? (ushort)(DesiredCredits - _available) : (ushort)0;
                    return true;
                }
            }

            public void Return(ushort credits)
            {
                lock (_lock)
                {
                    _available += credits;
                }
            }

            public void Reset()
            {
                lock (_lock)
                {
                    _available = 1;
                }
            }
        }

        /// <summary>
        /// Optional logging callback for production diagnostics.
        /// Set this to receive warnings about task timeouts, socket errors, etc.
        /// Example: SMB2Client.DiagnosticLogger = msg => _logger.LogWarning(msg);
        /// </summary>
        public static Action<string>? DiagnosticLogger { get; set; }

        /// <summary>
        /// Simplified pipeline-based socket wrapper that manages packet processing
        /// </summary>
        private sealed class PipelinedSocket : IDisposable
        {
            private readonly Socket _socket;
            private readonly NetworkStream _stream;
            private readonly CancellationTokenSource _cts;
            private readonly Pipe _pipe;
            private readonly Task _processingTask;
            private readonly Action<SessionPacket> _onPacket;
            private readonly Func<Exception, Task> _onError;

            public PipelinedSocket(Socket socket, Action<SessionPacket> onPacket, Func<Exception, Task> onError)
            {
                _onPacket = onPacket;
                _onError = onError;
                _socket = socket;

                // NetworkStream owns the socket - simplifies lifetime management
                _stream = new NetworkStream(socket, ownsSocket: true);
                _cts = new CancellationTokenSource();
                _pipe = new Pipe();

                // Single unified processing loop - use current TaskScheduler
                _processingTask = Task.Factory.StartNew(
                    () => ProcessPacketsAsync(_cts.Token),
                    _cts.Token,
                    TaskCreationOptions.None,
                    TaskScheduler.Current
                ).Unwrap();
            }

            public void Dispose()
            {
                _cts.Cancel();

                // Forcefully abort all pending socket I/O before disposing stream
                // Shutdown terminates pending IOCP operations (BeginReceive, etc.)
                try
                {
                    _socket.Shutdown(SocketShutdown.Both);
                    _socket.Close(0);
                }
                catch
                {
                    // Socket might not be connected
                }

                _stream.Dispose();
                _pipe.Writer.Complete();
                _pipe.Reader.Complete();
                _cts.Dispose();

                // Don't wait for _processingTask - it will exit immediately on its own
                // after stream disposal. Waiting can cause blocking and potential deadlocks
                // in high-volume scenarios (16K+ sockets).
            }

            private async Task ProcessPacketsAsync(CancellationToken cancellationToken)
            {
                // Use field pipe instead of creating inline
                var readTask = ReadFromStreamAsync(_stream, _pipe.Writer, cancellationToken);
                var parseTask = ParseAndDispatchAsync(_pipe.Reader, cancellationToken);

                try
                {
                    await Task.WhenAll(readTask, parseTask);
                }
                catch (OperationCanceledException)
                {
                    // Expected during cancellation - normal shutdown
                }
                catch (Exception ex)
                {
                    await _onError(ex);
                }
                // Pipeline completion handled in Dispose()
            }

            private async Task ReadFromStreamAsync(NetworkStream stream, PipeWriter writer, CancellationToken cancellationToken)
            {
                byte[] buffer = ArrayPool<byte>.Shared.Rent(4096);
                try
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        int bytesRead = await stream.ReadAsync(buffer, 0, 4096, cancellationToken);
                        if (bytesRead == 0)
                        {
                            break;
                        }

                        // Copy to pipe's buffer immediately - avoids pinning during flush
                        var memory = writer.GetMemory(bytesRead);
                        buffer.AsSpan(0, bytesRead).CopyTo(memory.Span);
                        writer.Advance(bytesRead);

                        await writer.FlushAsync(cancellationToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Do nothing
                }
                catch (Exception ex) when (ex is ObjectDisposedException or SocketException)
                {
                    await _onError(ex);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }

            private async Task ParseAndDispatchAsync(PipeReader reader, CancellationToken cancellationToken)
            {
                try
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        ReadResult result = await reader.ReadAsync(cancellationToken);
                        ReadOnlySequence<byte> buffer = result.Buffer;
                        SequencePosition consumed = buffer.Start;

                        while (TryParsePacket(ref buffer, out SessionPacket? packet, out SequencePosition packetEnd))
                        {
                            consumed = packetEnd;
                            if (packet != null)
                            {
                                _onPacket(packet);
                            }
                            buffer = buffer.Slice(packetEnd);
                        }

                        reader.AdvanceTo(consumed, buffer.End);

                        if (result.IsCompleted && buffer.Length == 0)
                        {
                            break;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Expected during cancellation - normal shutdown
                }
            }

            private static bool TryParsePacket(ref ReadOnlySequence<byte> buffer, out SessionPacket? packet, out SequencePosition packetEnd)
            {
                packet = null;
                packetEnd = buffer.Start;

                if (buffer.Length < SessionPacket.HeaderLength)
                {
                    return false;
                }

                Span<byte> headerSpan = stackalloc byte[SessionPacket.HeaderLength];
                buffer.Slice(0, SessionPacket.HeaderLength).CopyTo(headerSpan);
                int totalPacketLength = SessionPacket.GetSessionPacketLength(headerSpan.ToArray(), 0);

                if (buffer.Length < totalPacketLength)
                {
                    return false;
                }

                try
                {
                    // Use stackalloc for small packets, heap allocation for large ones
                    // This avoids ArrayPool hazard where GetSessionPacket might retain reference
                    byte[] packetData;
                    if (totalPacketLength <= 2048)
                    {
                        Span<byte> packetSpan = stackalloc byte[totalPacketLength];
                        buffer.Slice(0, totalPacketLength).CopyTo(packetSpan);
                        packetData = packetSpan.ToArray();
                    }
                    else
                    {
                        // Don't pool large packets - SessionPacket might retain reference
                        packetData = new byte[totalPacketLength];
                        buffer.Slice(0, totalPacketLength).CopyTo(packetData);
                    }

                    packet = SessionPacket.GetSessionPacket(packetData, 0);
                    packetEnd = buffer.GetPosition(totalPacketLength);
                    return true;
                }
                catch (Exception)
                {
                    packetEnd = buffer.GetPosition(1);
                    return false;
                }
            }
        }

        public static readonly int NetBiosOverTCPPort = 139;
        public static readonly int DirectTCPPort = 445;

        public static readonly uint ClientMaxTransactSize = 1048576;
        public static readonly uint ClientMaxReadSize = 1048576;
        public static readonly uint ClientMaxWriteSize = 1048576;
        public static readonly int DefaultResponseTimeoutInMilliseconds = 5000;

        private string? m_serverName;
        private SMBTransportType m_transport;

        // Socket ownership: PipelinedSocket's NetworkStream owns socket lifetime (ownsSocket: true)
        // This reference is kept for WRITING operations only - do NOT dispose directly
        // Reading/packet processing handled by PipelinedSocket
        private Socket? m_clientSocket;

        private int m_responseTimeoutInMilliseconds;

        private TaskCompletionSource<SessionPacket>? m_sessionResponseTcs;

        // Unified state management
        private ConnectionState _state = ConnectionState.Disconnected;
        private readonly SemaphoreSlim _stateLock = new(1, 1);
        private volatile Task? _pendingCleanup;

        private uint m_messageID;
        private SMB2Dialect m_dialect;
        private bool m_signingRequired;
        private byte[]? m_signingKey;
        private bool m_encryptSessionData;
        private byte[]? m_encryptionKey;
        private byte[]? m_decryptionKey;
        private uint m_maxTransactSize;
        private uint m_maxReadSize;
        private uint m_maxWriteSize;
        private ulong m_sessionID;
        private byte[]? m_securityBlob;
        private byte[]? m_sessionKey;
        private byte[]? m_preauthIntegrityHashValue;

        // Credit management
        private readonly CreditManager _credits = new();

        private PipelinedSocket? _pipeline;
        private readonly ConcurrentDictionary<ulong, TaskCompletionSource<SMB2Command>> m_pendingCommands = new();

        public override string ToString()
        {
            return $"SMB2Client[State={_state}]";
        }

        public async ValueTask DisposeAsync()
        {
            await CleanupAsync(true);
            _stateLock.Dispose();
        }

        // Finalizer removed - NetworkStream's finalizer handles socket cleanup
        // Accessing managed Socket from finalizer can cause deadlocks

        /// <summary>
        /// Unified cleanup method for both Dispose and Disconnect
        /// </summary>
        private async Task CleanupAsync(bool disposing)
        {
            PipelinedSocket? pipelineToDispose;

            await _stateLock.WaitAsync();
            try
            {
                if (_state == ConnectionState.Disposed) return;

                _state = disposing ? ConnectionState.Disposed : ConnectionState.Disconnecting;

                // Cancel all pending commands
                foreach (var kvp in m_pendingCommands)
                {
                    kvp.Value.TrySetCanceled();
                }
                m_pendingCommands.Clear();

                // Capture resources atomically
                pipelineToDispose = _pipeline;
#pragma warning disable IDISP003
                _pipeline = null;
                m_clientSocket = null;
#pragma warning restore IDISP003

                // Reset state
                m_messageID = 0;
                m_sessionID = 0;
                _credits.Reset();

                if (!disposing)
                {
                    _state = ConnectionState.Disconnected;
                }
            }
            finally
            {
                _stateLock.Release();
            }

            pipelineToDispose?.Dispose();
            _pendingCleanup = null;  // Clear after completion
        }

        private async Task EnsureCleanupCompleteAsync()
        {
            var cleanup = _pendingCleanup;
            if (cleanup != null && !cleanup.IsCompleted)
            {
                await cleanup;
            }
        }

        /// <summary>
        /// Callback for socket errors from PipelinedSocket
        /// </summary>
        private async Task OnSocketError(Exception ex)
        {
            DiagnosticLogger?.Invoke($"Socket error: {ex.Message}");

            bool shouldCleanup = false;
            await _stateLock.WaitAsync();
            try
            {
                if (_state >= ConnectionState.Connected && _state < ConnectionState.Disconnecting)
                {
                    _state = ConnectionState.Disconnecting;
                    shouldCleanup = true;
                }
            }
            finally
            {
                _stateLock.Release();
            }

            if (shouldCleanup)
            {
                try
                {
                    await CleanupAsync(false);
                }
                catch (Exception cleanupEx)
                {
                    DiagnosticLogger?.Invoke($"Error cleanup failed: {cleanupEx.Message}");
                }
            }
        }

        /// <param name="serverName">
        /// When a Windows Server host is using Failover Cluster and Cluster Shared Volumes, each of those CSV file shares is associated
        /// with a specific host name associated with the cluster and is not accessible using the node IP address or node host name.
        /// </param>
        public Task<ConnectResult> ConnectAsync(string serverName, SMBTransportType transport)
        {
            return ConnectAsync(serverName, transport, DefaultResponseTimeoutInMilliseconds);
        }

        public Task<ConnectResult> ConnectAsync(string serverName, SMBTransportType transport, int responseTimeoutInMilliseconds)
        {
            m_serverName = serverName;
            IPAddress[] hostAddresses = Dns.GetHostAddresses(serverName);
            if (hostAddresses.Length == 0)
            {
                return Task.FromResult(new ConnectResult() { ConnectStatus = ConnectStatus.UnableToResolve });
            }
            IPAddress serverAddress = IPAddressHelper.SelectAddressPreferIPv4(hostAddresses);
            return ConnectAsync(serverAddress, transport, responseTimeoutInMilliseconds);
        }

        public Task<ConnectResult> ConnectAsync(IPAddress serverAddress, SMBTransportType transport)
        {
            return ConnectAsync(serverAddress, transport, DefaultResponseTimeoutInMilliseconds);
        }

        public Task<ConnectResult> ConnectAsync(IPAddress serverAddress, SMBTransportType transport, int responseTimeoutInMilliseconds)
        {
            int port = (transport == SMBTransportType.DirectTCPTransport ? DirectTCPPort : NetBiosOverTCPPort);
            return ConnectAsync(serverAddress, transport, port, responseTimeoutInMilliseconds);
        }

        protected internal async Task<ConnectResult> ConnectAsync(IPAddress serverAddress, SMBTransportType transport, int port, int responseTimeoutInMilliseconds)
        {
            await EnsureCleanupCompleteAsync();  // Wait for any pending cleanup

            if (m_serverName == null)
            {
                m_serverName = serverAddress.ToString();
            }

            m_transport = transport;

            // Check if already connected using state
            await _stateLock.WaitAsync();
            var currentState = _state;
            _stateLock.Release();

            if (currentState >= ConnectionState.Connected && currentState < ConnectionState.Disposed)
            {
                return new ConnectResult() { ConnectStatus = ConnectStatus.Success };
            }

            m_responseTimeoutInMilliseconds = responseTimeoutInMilliseconds;
            var connectResult = await ConnectSocketAsync(serverAddress, port);
            if (connectResult.ConnectStatus != ConnectStatus.Success)
            {
                return connectResult;
            }

            if (transport == SMBTransportType.NetBiosOverTCP)
            {
                if (m_clientSocket == null)
                {
                    await CleanupAsync(false);
                    return new ConnectResult() { ConnectStatus = ConnectStatus.ConnectFailed };
                }

                SessionRequestPacket sessionRequest = new SessionRequestPacket();
                sessionRequest.CalledName = NetBiosUtils.GetMSNetBiosName("*SMBSERVER", NetBiosSuffix.FileServerService);
                sessionRequest.CallingName = NetBiosUtils.GetMSNetBiosName(Environment.MachineName, NetBiosSuffix.WorkstationService);
                await TrySendPacketAsync(m_clientSocket, sessionRequest);

                SessionPacket? sessionResponsePacket = await WaitForSessionResponsePacketAsync();
                if (!(sessionResponsePacket is PositiveSessionResponsePacket))
                {
                    // Dispose entire pipeline - socket is owned by NetworkStream
                    await CleanupAsync(false);
                    connectResult = await ConnectSocketAsync(serverAddress, port);
                    if (connectResult.ConnectStatus != ConnectStatus.Success)
                    {
                        return connectResult;
                    }

                    if (m_clientSocket == null)
                    {
                        await CleanupAsync(false);
                        return new ConnectResult() { ConnectStatus = ConnectStatus.ConnectFailed };
                    }

                    NameServiceClient nameServiceClient = new NameServiceClient(serverAddress);
                    string serverName = nameServiceClient.GetServerName();
                    if (serverName == null)
                    {
                        await CleanupAsync(false);
                        return new ConnectResult() { ConnectStatus = ConnectStatus.UnableToGetServerName };
                    }

                    sessionRequest.CalledName = serverName;
                    await TrySendPacketAsync(m_clientSocket, sessionRequest);

                    sessionResponsePacket = await WaitForSessionResponsePacketAsync();
                    if (!(sessionResponsePacket is PositiveSessionResponsePacket))
                    {
                        await CleanupAsync(false);
                        return new ConnectResult() { ConnectStatus = ConnectStatus.NoPositiveSessionResponse };
                    }
                }
            }

            bool supportsDialect = await NegotiateDialectAsync();
            if (!supportsDialect)
            {
                // Negotiation failed - use CleanupAsync for consistent cleanup
                await CleanupAsync(false);
                return new ConnectResult(){ConnectStatus = ConnectStatus.NegotiateFailed };
            }

            await _stateLock.WaitAsync();
            _state = ConnectionState.Connected;
            _stateLock.Release();

            return new ConnectResult(){ConnectStatus = ConnectStatus.Success};
        }

        private async Task<ConnectResult> ConnectSocketAsync(IPAddress serverAddress, int port)
        {
            // Phase 1: Create and connect new socket (no lock needed)
            var newSocket = new Socket(serverAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp);

            try
            {
                var connectTask = newSocket.ConnectAsync(serverAddress, port);
                var timeoutTask = Task.Delay(m_responseTimeoutInMilliseconds);
                var completedTask = await Task.WhenAny(connectTask, timeoutTask);

                if (completedTask == timeoutTask)
                {
                    // Connection timed out - forcefully abort IOCP operation
                    try
                    {
                        newSocket.Shutdown(SocketShutdown.Both);
                        newSocket.Close(0);
                    }
                    catch
                    {
                        // Socket might not be connected
                    }
                    newSocket.Dispose();
                    await _stateLock.WaitAsync();
                    try
                    {
                        _state = ConnectionState.Disconnected;
                    }
                    finally
                    {
                        _stateLock.Release();
                    }
                    return new ConnectResult { ConnectStatus = ConnectStatus.ConnectFailed };
                }

                await connectTask;
            }
            catch (SocketException)
            {
                try
                {
                    newSocket.Shutdown(SocketShutdown.Both);
                    newSocket.Close(0);
                }
                catch
                {
                    // Socket might not be connected
                }
                newSocket.Dispose();
                await _stateLock.WaitAsync();
                try
                {
                    _state = ConnectionState.Disconnected;
                }
                finally
                {
                    _stateLock.Release();
                }
                return new ConnectResult { ConnectStatus = ConnectStatus.ConnectFailed };
            }

            // Phase 2: Create pipeline wrapper
            PipelinedSocket newPipeline;
            try
            {
                newPipeline = new PipelinedSocket(newSocket, DispatchParsedPacket, OnSocketError);
            }
            catch (Exception)
            {
                try
                {
                    newSocket.Shutdown(SocketShutdown.Both);
                    newSocket.Close(0);
                }
                catch
                {
                    // Socket might not be connected
                }
                newSocket.Dispose();
                await _stateLock.WaitAsync();
                try
                {
                    _state = ConnectionState.Disconnected;
                }
                finally
                {
                    _stateLock.Release();
                }
                throw;
            }

            // Phase 3: Atomic swap under lock
            await SwapConnectionAsync(newSocket, newPipeline);

            return new ConnectResult { ConnectStatus = ConnectStatus.Success };
        }

        private async Task SwapConnectionAsync(Socket newSocket, PipelinedSocket newPipeline)
        {
            PipelinedSocket? oldPipeline;

            await _stateLock.WaitAsync();
            try
            {
                if (_state == ConnectionState.Disposed)
                {
                    // Client is disposing - cleanup new resources and abort
                    _stateLock.Release();
                    newPipeline.Dispose();
                    return;
                }

                // Capture old resources
                oldPipeline = _pipeline;

                // Install new resources
#pragma warning disable IDISP003
                _pipeline = newPipeline;
                m_clientSocket = newSocket;
#pragma warning restore IDISP003
                _state = ConnectionState.Connecting;
            }
            finally
            {
                // Only release if not already released in disposal path
                if (_stateLock.CurrentCount == 0)
                {
                    _stateLock.Release();
                }
            }

            // Dispose old pipeline synchronously
            oldPipeline?.Dispose();
        }

        public async Task DisconnectAsync()
        {
            await CleanupAsync(false);
        }

        private async Task<bool> NegotiateDialectAsync()
        {
            NegotiateRequest request = new NegotiateRequest();
            request.SecurityMode = SecurityMode.SigningEnabled;
            request.Capabilities = Capabilities.Encryption;
            request.ClientGuid = Guid.NewGuid();
            request.ClientStartTime = DateTime.Now;
            request.Dialects.Add(SMB2Dialect.SMB202);
            request.Dialects.Add(SMB2Dialect.SMB210);
            request.Dialects.Add(SMB2Dialect.SMB300);
#if SMB302_CLIENT
            request.Dialects.Add(SMB2Dialect.SMB302);
#endif
#if SMB311_CLIENT
            request.Dialects.Add(SMB2Dialect.SMB311);
            request.NegotiateContextList = GetNegotiateContextList();
            m_preauthIntegrityHashValue = new byte[64];
#endif
            await TrySendCommandAsync(request);
            NegotiateResponse? response = await WaitForCommandAsync(request.MessageID) as NegotiateResponse;
            if (response != null && response.Header.Status == NTStatus.STATUS_SUCCESS)
            {
                m_dialect = response.DialectRevision;
                // [MS-SMB2] 3.3.5.7 If Connection.Dialect is "3.1.1" and Session.IsAnonymous and Session.IsGuest
                // are set to FALSE and the request is not signed or not encrypted, then the server MUST disconnect the connection.
                m_signingRequired = (response.SecurityMode & SecurityMode.SigningRequired) > 0 ||
                                    response.DialectRevision == SMB2Dialect.SMB311;
                m_maxTransactSize = Math.Min(response.MaxTransactSize, ClientMaxTransactSize);
                m_maxReadSize = Math.Min(response.MaxReadSize, ClientMaxReadSize);
                m_maxWriteSize = Math.Min(response.MaxWriteSize, ClientMaxWriteSize);
                m_securityBlob = response.SecurityBuffer;
                return true;
            }
            return false;
        }

        public Task<NTStatus> LoginAsync(string domainName, string userName, string password)
        {
            return LoginAsync(domainName, userName, password, AuthenticationMethod.NTLMv2);
        }

        public Task<NTStatus> LoginAsync(string domainName, string userName, string password, AuthenticationMethod authenticationMethod)
        {
            string spn = string.Format("cifs/{0}", m_serverName);
            NTLMAuthenticationClient authenticationClient = new NTLMAuthenticationClient(domainName, userName, password, spn, authenticationMethod);
            return LoginAsync(authenticationClient);
        }

        public async Task<NTStatus> LoginAsync(IAuthenticationClient authenticationClient)
        {
            await _stateLock.WaitAsync();
            var currentState = _state;
            _stateLock.Release();

            if (currentState < ConnectionState.Connected)
            {
                throw new InvalidOperationException("A connection must be successfully established before attempting login");
            }

            byte[] negotiateMessage = authenticationClient.InitializeSecurityContext(m_securityBlob);
            if (negotiateMessage == null)
            {
                return NTStatus.SEC_E_INVALID_TOKEN;
            }

            SessionSetupRequest request = new SessionSetupRequest();
            request.SecurityMode = SecurityMode.SigningEnabled;
            request.SecurityBuffer = negotiateMessage;
            await TrySendCommandAsync(request);
            SMB2Command? response = await WaitForCommandAsync(request.MessageID);
            while (response is SessionSetupResponse sessionSetupResponse && response.Header.Status == NTStatus.STATUS_MORE_PROCESSING_REQUIRED)
            {
                byte[] authenticateMessage = authenticationClient.InitializeSecurityContext(sessionSetupResponse.SecurityBuffer);
                if (authenticateMessage == null)
                {
                    return NTStatus.SEC_E_INVALID_TOKEN;
                }

                m_sessionID = response.Header.SessionID;
                request = new SessionSetupRequest();
                request.SecurityMode = SecurityMode.SigningEnabled;
                request.SecurityBuffer = authenticateMessage;
                await TrySendCommandAsync(request);
                response = await WaitForCommandAsync(request.MessageID);
            }

            if (response is SessionSetupResponse finalSessionSetupResponse)
            {
                bool loginSucceeded = (response.Header.Status == NTStatus.STATUS_SUCCESS);
                if (loginSucceeded)
                {
                    await _stateLock.WaitAsync();
                    _state = ConnectionState.LoggedIn;
                    _stateLock.Release();

                    m_sessionID = response.Header.SessionID;
                    m_sessionKey = authenticationClient.GetSessionKey();
                    SessionFlags sessionFlags = finalSessionSetupResponse.SessionFlags;
                    if ((sessionFlags & SessionFlags.IsGuest) > 0)
                    {
                        // [MS-SMB2] 3.2.5.3.1 If the SMB2_SESSION_FLAG_IS_GUEST bit is set in the SessionFlags field of the SMB2
                        // SESSION_SETUP Response and if RequireMessageSigning is FALSE, Session.SigningRequired MUST be set to FALSE.
                        m_signingRequired = false;
                    }
                    else
                    {
                        m_signingKey = SMB2Cryptography.GenerateSigningKey(m_sessionKey, m_dialect, m_preauthIntegrityHashValue);
                    }

                    if (m_dialect >= SMB2Dialect.SMB300)
                    {
                        m_encryptSessionData = (sessionFlags & SessionFlags.EncryptData) > 0;
                        m_encryptionKey = SMB2Cryptography.GenerateClientEncryptionKey(m_sessionKey, m_dialect, m_preauthIntegrityHashValue);
                        m_decryptionKey = SMB2Cryptography.GenerateClientDecryptionKey(m_sessionKey, m_dialect, m_preauthIntegrityHashValue);
                    }
                }
                return response.Header.Status;
            }
            else if (response is ErrorResponse errorResponse)
            {
                return errorResponse.Header.Status;
            }
            else
            {
                return NTStatus.STATUS_INVALID_SMB;
            }
        }

        public async Task<NTStatus> LogoffAsync()
        {
            if (_state < ConnectionState.Connected)
            {
                throw new InvalidOperationException("A login session must be successfully established before attempting logoff");
            }

            LogoffRequest request = new LogoffRequest();
            await TrySendCommandAsync(request);

            SMB2Command? response = await WaitForCommandAsync(request.MessageID);
            if (response != null)
            {
                // Transition back to Connected (not LoggedIn) on successful logoff
                if (response.Header.Status == NTStatus.STATUS_SUCCESS)
                {
                    await _stateLock.WaitAsync();
                    _state = ConnectionState.Connected;
                    _stateLock.Release();
                }
                return response.Header.Status;
            }
            return NTStatus.STATUS_INVALID_SMB;
        }

        public async Task<(NTStatus status, List<string>? shares)> ListSharesAsync()
        {
            if (_state != ConnectionState.LoggedIn)
            {
                throw new InvalidOperationException("A login session must be successfully established before retrieving share list");
            }

            var (status, namedPipeShare) = await TreeConnectAsync("IPC$");
            if (namedPipeShare == null)
            {
                return (status, null);
            }

            var (status2, shares) = await ServerServiceHelper
                .ListSharesAsync(namedPipeShare, m_serverName, SMBLibrary.Services.ShareType.DiskDrive)
                ;
            await namedPipeShare.DisconnectAsync();
            return (status2, shares);
        }

        public async Task<(NTStatus status, ISMBFileStoreAsync? fileStore)> TreeConnectAsync(string shareName)
        {
            if (_state != ConnectionState.LoggedIn)
            {
                throw new InvalidOperationException("A login session must be successfully established before connecting to a share");
            }

            string sharePath = String.Format(@"\\{0}\{1}", m_serverName, shareName);
            TreeConnectRequest request = new TreeConnectRequest();
            request.Path = sharePath;
            await TrySendCommandAsync(request);
            SMB2Command? response = await WaitForCommandAsync(request.MessageID);
            NTStatus status;
            if (response != null)
            {
                status = response.Header.Status;
                if (response.Header.Status == NTStatus.STATUS_SUCCESS && response is TreeConnectResponse)
                {
                    bool encryptShareData = (((TreeConnectResponse)response).ShareFlags & ShareFlags.EncryptData) > 0;
                    return (status, new SMB2FileStore(this, response.Header.TreeID, m_encryptSessionData || encryptShareData));
                }
            }
            else
            {
                status = NTStatus.STATUS_INVALID_SMB;
            }
            return (status, null);
        }

        internal async Task<SMB2Command?> WaitForCommandAsync(ulong messageID)
        {
            if (m_pendingCommands.TryGetValue(messageID, out var tcs))
            {
                try
                {
                    using var cts = new CancellationTokenSource(m_responseTimeoutInMilliseconds);
                    var delayTask = Task.Delay(Timeout.Infinite, cts.Token);
                    var completedTask = await Task.WhenAny(tcs.Task, delayTask);

                    if (completedTask == tcs.Task)
                    {
                        cts.Cancel();
                        var command = await tcs.Task;
                        return command;
                    }

                    // Timeout - cancel delay task before CTS disposal
                    cts.Cancel();
                    DiagnosticLogger?.Invoke($"Command {messageID} timed out, closing connection");
                    _pendingCleanup = Task.Factory.StartNew(
                        () => CleanupAsync(false),
                        CancellationToken.None,
                        TaskCreationOptions.None,
                        TaskScheduler.Current
                    ).Unwrap();  // Fire-and-forget, store task
                }
                catch (TaskCanceledException)
                {
                    // Timeout or cancellation
                }
                catch (OperationCanceledException)
                {
                    // Timeout or cancellation
                }
                catch (AggregateException ex) when (ex.InnerException is OperationCanceledException)
                {
                    // Timeout or cancellation
                }
                finally
                {
                    m_pendingCommands.TryRemove(messageID, out _);
                }
            }
            return null;
        }

        internal async Task<SessionPacket?> WaitForSessionResponsePacketAsync()
        {
            var tcs = new TaskCompletionSource<SessionPacket>();
            m_sessionResponseTcs = tcs;

            using var cts = new CancellationTokenSource(m_responseTimeoutInMilliseconds);
            var timeoutTask = Task.Delay(Timeout.Infinite, cts.Token);
            var completedTask = await Task.WhenAny(tcs.Task, timeoutTask);

            // Atomically clear TCS reference to prevent DispatchParsedPacket from completing abandoned task
            Interlocked.Exchange(ref m_sessionResponseTcs, null);

            if (completedTask == tcs.Task)
            {
                cts.Cancel();
                return await tcs.Task;
            }

            // Timeout - cancel delay task before CTS disposal
            cts.Cancel();
            return null;
        }

        internal async Task<(SMB2Command?, bool connectionTerminated)> WaitForCommand2Async(ulong messageID)
        {
            var response = await WaitForCommandAsync(messageID);

            // Check if connection is still valid - use _pipeline since it owns the socket
            bool connectionTerminated = (_state < ConnectionState.Connected || _pipeline == null);

            return (response, connectionTerminated);
        }

        internal Task TrySendCommandAsync(SMB2Command request)
        {
            return TrySendCommandAsync(request, m_encryptSessionData);
        }

        internal async Task TrySendCommandAsync(SMB2Command request, bool encryptData)
        {
            if (m_dialect == SMB2Dialect.SMB202 || m_transport == SMBTransportType.NetBiosOverTCP)
            {
                request.Header.CreditCharge = 0;
                request.Header.Credits = 1;
                // For SMB 2.0.2, credits are simpler - just consume 1
                if (!_credits.TryConsume(1, out ushort grant))
                {
                    throw new InvalidOperationException("Not enough credits");
                }
            }
            else
            {
                if (request.Header.CreditCharge == 0)
                {
                    request.Header.CreditCharge = 1;
                }

                if (!_credits.TryConsume(request.Header.CreditCharge, out ushort grant))
                {
                    throw new InvalidOperationException("Not enough credits");
                }

                request.Header.Credits = grant;
            }

            request.Header.MessageID = m_messageID;
            request.Header.SessionID = m_sessionID;

            // Register pending response BEFORE sending the command to avoid race condition
            var tcs = new TaskCompletionSource<SMB2Command>(TaskCreationOptions.RunContinuationsAsynchronously);
            m_pendingCommands[request.Header.MessageID] = tcs;

            // [MS-SMB2] If the client encrypts the message [..] then the client MUST set the Signature field of the SMB2 header to zero
            if (m_signingRequired && !encryptData)
            {
                request.Header.IsSigned = (m_sessionID != 0 && ((request.CommandName == SMB2CommandName.TreeConnect || request.Header.TreeID != 0) ||
                                                                (m_dialect >= SMB2Dialect.SMB300 && request.CommandName == SMB2CommandName.Logoff)));
                if (request.Header.IsSigned)
                {
                    request.Header.Signature = new byte[16]; // Request could be reused
                    byte[] buffer = request.GetBytes();
                    byte[] signature = SMB2Cryptography.CalculateSignature(m_signingKey, m_dialect, buffer, 0, buffer.Length);
                    // [MS-SMB2] The first 16 bytes of the hash MUST be copied into the 16-byte signature field of the SMB2 Header.
                    request.Header.Signature = ByteReader.ReadBytes(signature, 0, 16);
                }
            }

            await TrySendCommandAsync(m_clientSocket!, request, encryptData ? m_encryptionKey : null);
            if (m_dialect == SMB2Dialect.SMB202 || m_transport == SMBTransportType.NetBiosOverTCP)
            {
                m_messageID++;
            }
            else
            {
                m_messageID += request.Header.CreditCharge;
            }
        }

#if SMB311_CLIENT
        /// <remarks>SMB 3.1.1 only</remarks>
        private List<NegotiateContext> GetNegotiateContextList()
        {
            PreAuthIntegrityCapabilities preAuthIntegrityCapabilities = new PreAuthIntegrityCapabilities();
            preAuthIntegrityCapabilities.HashAlgorithms.Add(HashAlgorithm.SHA512);
            preAuthIntegrityCapabilities.Salt = new byte[32];

            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(preAuthIntegrityCapabilities.Salt);

            EncryptionCapabilities encryptionCapabilities = new EncryptionCapabilities();
            encryptionCapabilities.Ciphers.Add(CipherAlgorithm.Aes128Ccm);

            return new List<NegotiateContext>()
            {
                preAuthIntegrityCapabilities,
                encryptionCapabilities
            };
        }
#endif

        public uint MaxTransactSize
        {
            get
            {
                return m_maxTransactSize;
            }
        }

        public uint MaxReadSize
        {
            get
            {
                return m_maxReadSize;
            }
        }

        public uint MaxWriteSize
        {
            get
            {
                return m_maxWriteSize;
            }
        }

        public bool IsConnected
        {
            get
            {
                return _state >= ConnectionState.Connected && _state < ConnectionState.Disposed;
            }
        }

        public bool IsLoggedIn
        {
            get
            {
                return _state == ConnectionState.LoggedIn;
            }
        }

        public async Task<NTStatus> EchoAsync()
        {
            var request = new EchoRequest();
            await TrySendCommandAsync(request);
            var response = await WaitForCommandAsync(request.MessageID);
            if (response != null)
            {
                return response.Header.Status;
            }

            return NTStatus.STATUS_INVALID_SMB;
        }

        private async Task TrySendCommandAsync(Socket socket, SMB2Command request, byte[]? encryptionKey)
        {
            SessionMessagePacket packet = new SessionMessagePacket();
            if (encryptionKey != null)
            {
                byte[] requestBytes = request.GetBytes();
                packet.Trailer = SMB2Cryptography.TransformMessage(encryptionKey, requestBytes, request.Header.SessionID);
            }
            else
            {
                packet.Trailer = request.GetBytes();
                if (m_preauthIntegrityHashValue != null && (request is NegotiateRequest || request is SessionSetupRequest))
                {
                    m_preauthIntegrityHashValue = SMB2Cryptography.ComputeHash(HashAlgorithm.SHA512, ByteUtils.Concatenate(m_preauthIntegrityHashValue, packet.Trailer));
                }
            }

            await TrySendPacketAsync(socket, packet);
        }

        private async Task TrySendPacketAsync(Socket socket, SessionPacket packet)
        {
            try
            {
                byte[] buffer = ArrayPool<byte>.Shared.Rent(packet.Length);
                try
                {
                    int size = packet.GetBytes(buffer, 0);
                    await socket.SendAsync(new ArraySegment<byte>(buffer, 0, size), SocketFlags.None);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
            catch (SocketException ex)
            {
                await OnSocketError(ex);
            }
            catch (ObjectDisposedException ex)
            {
                await OnSocketError(ex);
            }
        }

        private void DispatchParsedPacket(SessionPacket? packet)
        {
            // This logic should match the old ProcessPacket, but without ConnectionState
            if (packet is SessionMessagePacket)
            {
                byte[] messageBytes;
#pragma warning disable S1066 // Collapsible if statements - kept separate for clarity
                if (m_dialect >= SMB2Dialect.SMB300 && SMB2TransformHeader.IsTransformHeader(packet.Trailer, 0))
                {
                    SMB2TransformHeader transformHeader = new SMB2TransformHeader(packet.Trailer, 0);
                    byte[] encryptedMessage = ByteReader.ReadBytes(packet.Trailer, SMB2TransformHeader.Length, (int)transformHeader.OriginalMessageSize);
                    messageBytes = SMB2Cryptography.DecryptMessage(m_decryptionKey, transformHeader, encryptedMessage);
                }
#pragma warning restore S1066
                else
                {
                    messageBytes = packet.Trailer;
                }
                SMB2Command command;
                try
                {
                    command = SMB2Command.ReadResponse(messageBytes, 0);
                }
                catch { return; }
                if (m_preauthIntegrityHashValue != null && (command is NegotiateResponse || (command is SessionSetupResponse sessionSetupResponse && sessionSetupResponse.Header.Status == NTStatus.STATUS_MORE_PROCESSING_REQUIRED)))
                {
                    m_preauthIntegrityHashValue = SMB2Cryptography.ComputeHash(HashAlgorithm.SHA512, ByteUtils.Concatenate(m_preauthIntegrityHashValue, messageBytes));
                }
                _credits.Return(command.Header.Credits);

                if (command.Header.MessageID != 0xFFFFFFFFFFFFFFFF || command.Header.Command == SMB2CommandName.OplockBreak)
                {
                    if (m_pendingCommands.TryGetValue(command.Header.MessageID, out var tcs))
                    {
                        // Don't complete TCS for pending responses - wait for final response
                        if (!(command.Header.IsAsync && command.Header.Status == NTStatus.STATUS_PENDING))
                        {
                            tcs.SetResult(command);
                        }
                    }
                }
            }
            else if ((packet is PositiveSessionResponsePacket || packet is NegativeSessionResponsePacket) && m_transport == SMBTransportType.NetBiosOverTCP)
            {
                m_sessionResponseTcs?.TrySetResult(packet);
            }
        }
    }
}
