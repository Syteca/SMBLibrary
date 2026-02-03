/* Copyright (C) 2024 Tal Aloni <tal.aloni.il@gmail.com>. All rights reserved.
 *
 * You can redistribute this program and/or modify it under the terms of
 * the GNU Lesser Public License as published by the Free Software Foundation,
 * either version 3 of the License, or (at your option) any later version.
 */

using SMBLibrary.Authentication.GSSAPI;
using SMBLibrary.Authentication.NTLM;
using SMBLibrary.Client;
using SMBLibrary.Server;
using System;
using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace SMBLibrary.Tests.Unit.IntegrationTests
{

    public class LoginTests : IDisposable
    {
        private int m_serverPort;
        private SMBServer m_server;

        public LoginTests()
        {
            m_serverPort = 1000 + new Random().Next(50000);
            SMBShareCollection shares = new SMBShareCollection();
            IGSSMechanism gssMechanism = new IndependentNTLMAuthenticationProvider((_) => "password");
            GSSProvider gssProvider = new GSSProvider(gssMechanism);
            m_server = new SMBServer(shares, gssProvider);
            m_server.Start(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, false, true, false, null);
        }

        public void Dispose()
        {
            m_server?.Stop();
        }

        [Fact]
        public async Task When_ValidCredentialsProvided_LoginSucceed()
        {
            // Arrange
            SMB2Client client = new SMB2Client();
            await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, 5000).ConfigureAwait(false);

            // Act
            NTStatus status = await client.LoginAsync("", "John", "password").ConfigureAwait(false);

            // Assert
            Assert.Equal(NTStatus.STATUS_SUCCESS, status);
        }

        [Fact]
        public async Task When_ClientDisconnectAndReconnect_LoginSucceed()
        {
            // Arrange
            SMB2Client client = new SMB2Client();
            await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, 5000).ConfigureAwait(false);

            // Act
            NTStatus status = await client.LoginAsync("", "John", "password").ConfigureAwait(false);
            Assert.Equal(NTStatus.STATUS_SUCCESS, status);
            status = await client.LogoffAsync().ConfigureAwait(false);
            Assert.Equal(NTStatus.STATUS_SUCCESS, status);
            await client.DisconnectAsync().ConfigureAwait(false);
            await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, 5000).ConfigureAwait(false);
            status = await client.LoginAsync("", "John", "password").ConfigureAwait(false);

            // Assert
            Assert.Equal(NTStatus.STATUS_SUCCESS, status);
        }

        [Fact]
        public async Task When_InvalidCredentialsProvided_LoginFails()
        {
            // Arrange
            SMB2Client client = new SMB2Client();
            await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, 5000).ConfigureAwait(false);

            // Act
            NTStatus status = await client.LoginAsync("", "John", "Password").ConfigureAwait(false);

            // Assert
            Assert.Equal(NTStatus.STATUS_LOGON_FAILURE, status);
        }
    }
}
