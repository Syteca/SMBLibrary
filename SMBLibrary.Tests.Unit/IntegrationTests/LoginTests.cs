/* Copyright (C) 2024-2025 Tal Aloni <tal.aloni.il@gmail.com>. All rights reserved.
 * 
 * You can redistribute this program and/or modify it under the terms of
 * the GNU Lesser Public License as published by the Free Software Foundation,
 * either version 3 of the License, or (at your option) any later version.
 */
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SMBLibrary.Authentication.GSSAPI;
using SMBLibrary.Authentication.NTLM;
using SMBLibrary.Client;
using SMBLibrary.Server;
using System;
using System.Net;
using System.Threading.Tasks;

namespace SMBLibrary.Tests.IntegrationTests
{
    [TestClass]
    public class LoginTests
    {
        private static Random s_seedGenerator = new Random();

        private int m_serverPort;
        private SMBServer m_server;

        [TestInitialize]
        public void Initialize()
        {
            m_serverPort = 1000 + new Random(s_seedGenerator.Next()).Next(50000);
            SMBShareCollection shares = new SMBShareCollection();
            IGSSMechanism gssMechanism = new IndependentNTLMAuthenticationProvider((username) => "password");
            GSSProvider gssProvider = new GSSProvider(gssMechanism);
            m_server = new SMBServer(shares, gssProvider);
            m_server.Start(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, false, true, false, null);
        }

        [TestCleanup]
        public void Cleanup()
        {
            m_server.Stop();
        }

        [TestMethod]
        public async Task When_ValidCredentialsProvided_LoginSucceed()
        {
            // Arrange
            SMB2Client client = new SMB2Client();
            var connectResult = await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, SMB2Client.DefaultResponseTimeoutInMilliseconds);
            Assert.AreEqual(ConnectStatus.Success, connectResult.ConnectStatus);

            // Act
            NTStatus status = await client.LoginAsync("", "John", "password");

            // Assert
            Assert.AreEqual(NTStatus.STATUS_SUCCESS, status);
        }

        [TestMethod]
        public async Task When_ClientDisconnectAndReconnect_LoginSucceed()
        {
            // Arrange
            SMB2Client client = new SMB2Client();
            var connectResult = await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, SMB2Client.DefaultResponseTimeoutInMilliseconds);
            Assert.AreEqual(ConnectStatus.Success, connectResult.ConnectStatus);

            // Act
            NTStatus status = await client.LoginAsync("", "John", "password");
            Assert.AreEqual(NTStatus.STATUS_SUCCESS, status);
            status = await client.LogoffAsync();
            Assert.AreEqual(NTStatus.STATUS_SUCCESS, status);
            await client.DisconnectAsync();
            connectResult = await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, SMB2Client.DefaultResponseTimeoutInMilliseconds);
            Assert.AreEqual(ConnectStatus.Success, connectResult.ConnectStatus);
            status = await client.LoginAsync("", "John", "password");

            // Assert
            Assert.AreEqual(NTStatus.STATUS_SUCCESS, status);
        }

        [TestMethod]
        public async Task When_InvalidCredentialsProvided_LoginFails()
        {
            // Arrange
            SMB2Client client = new SMB2Client();
            var connectResult = await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, SMB2Client.DefaultResponseTimeoutInMilliseconds);
            Assert.AreEqual(ConnectStatus.Success, connectResult.ConnectStatus);

            // Act
            NTStatus status = await client.LoginAsync("", "John", "Password");

            // Assert
            Assert.AreEqual(NTStatus.STATUS_LOGON_FAILURE, status);
        }
    }
}
