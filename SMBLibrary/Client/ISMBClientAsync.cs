/* Copyright (C) 2017-2022 Tal Aloni <tal.aloni.il@gmail.com>. All rights reserved.
 * Copyright (C) 2026 Syteca. All rights reserved.
 *
 * You can redistribute this program and/or modify it under the terms of
 * the GNU Lesser Public License as published by the Free Software Foundation,
 * either version 3 of the License, or (at your option) any later version.
 */

#nullable enable
using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;

namespace SMBLibrary.Client
{
    public enum ConnectStatus
    {
        Success,
        ConnectFailed,
        NegotiateFailed,
        Disposing,
        UnableToResolve,
        UnableToGetServerName,
        NoPositiveSessionResponse
    }

    public class ConnectResult
    {
        public ConnectStatus ConnectStatus { get; internal set; }
    }

    public interface ISMBClientAsync : IAsyncDisposable
    {
        Task<ConnectResult> ConnectAsync(string serverName, SMBTransportType transport);

        Task<ConnectResult> ConnectAsync(IPAddress serverAddress, SMBTransportType transport);

        Task DisconnectAsync();

        Task<NTStatus> LoginAsync(string domainName, string userName, string password);

        Task<NTStatus> LoginAsync(string domainName, string userName, string password, AuthenticationMethod authenticationMethod);

        Task<NTStatus> LogoffAsync();

        Task<(NTStatus status, List<string>? shares)> ListSharesAsync();

        Task<(NTStatus status, ISMBFileStoreAsync? fileStore)> TreeConnectAsync(string shareName);

        uint MaxReadSize
        {
            get;
        }

        uint MaxWriteSize
        {
            get;
        }

        bool IsConnected
        {
            get;
        }

        Task<NTStatus> EchoAsync();
    }
}
