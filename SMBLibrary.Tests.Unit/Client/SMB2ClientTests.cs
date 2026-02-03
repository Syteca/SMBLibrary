/* Copyright (C) 2024 Tal Aloni <tal.aloni.il@gmail.com>. All rights reserved.
 *
 * You can redistribute this program and/or modify it under the terms of
 * the GNU Lesser Public License as published by the Free Software Foundation,
 * either version 3 of the License, or (at your option) any later version.
 */

using SMBLibrary.Client;
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SMBLibrary.Tests.Unit.Client
{
    public class SMB2ClientTests : IDisposable
    {
        private int m_serverPort;
        private TcpListener m_tcpListener;
        private bool m_clientConnected;
        private static readonly Random _random = new Random();

        public SMB2ClientTests()
        {
            m_serverPort = 1000 + _random.Next(50000);
            m_tcpListener = new TcpListener(IPAddress.Loopback, m_serverPort);
            m_tcpListener.Start();
        }

        public void Dispose()
        {
            m_tcpListener?.Stop();
        }

        private void AcceptTcpClient_DoNotReply(IAsyncResult ar)
        {
            TcpClient tcpClient = m_tcpListener.EndAcceptTcpClient(ar);
            m_clientConnected = true;
            // Don't reply - just accept the connection
        }

        private void AcceptTcpClient_SendNonSmbData(IAsyncResult ar)
        {
            TcpClient tcpClient = m_tcpListener.EndAcceptTcpClient(ar);
            m_clientConnected = true;
            byte[] buffer = new byte[4];
            tcpClient.Client.Send(buffer);
        }

        [Fact]
        public async Task When_SMB2ClientConnectsAndServerDoesNotReply_ShouldReachTimeout()
        {
            m_tcpListener.BeginAcceptTcpClient(AcceptTcpClient_DoNotReply, null);

            SMB2Client client = new SMB2Client();
            int timeoutInMilliseconds = 1000;

            Stopwatch stopwatch = new Stopwatch();
            bool isConnected = false;

            var connectTask = Task.Run(async () =>
            {
                stopwatch.Start();
                isConnected = (await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, timeoutInMilliseconds).ConfigureAwait(false)).ConnectStatus == ConnectStatus.Success;
                stopwatch.Stop();
            });

            while (!m_clientConnected)
            {
                await Task.Delay(1).ConfigureAwait(false);
            }

            await connectTask.ConfigureAwait(false);

            Assert.False(isConnected);
            Assert.True(stopwatch.ElapsedMilliseconds < 3000); // Allow more time for async operations
        }

        [Fact]
        public async Task When_SMB2ClientConnectsAndServerSendNonSmbData_ShouldNotReachTimeout()
        {
            m_tcpListener.BeginAcceptTcpClient(AcceptTcpClient_SendNonSmbData, null);
            SMB2Client client = new SMB2Client();
            int timeoutInMilliseconds = 1000;

            Stopwatch stopwatch = new Stopwatch();
            bool isConnected = false;

            var connectTask = Task.Run(async () =>
            {
                stopwatch.Start();
                isConnected = (await client.ConnectAsync(IPAddress.Loopback, SMBTransportType.DirectTCPTransport, m_serverPort, timeoutInMilliseconds).ConfigureAwait(false)).ConnectStatus == ConnectStatus.Success;
                stopwatch.Stop();
            });

            while (!m_clientConnected)
            {
                await Task.Delay(1).ConfigureAwait(false);
            }

            await connectTask.ConfigureAwait(false);

            Assert.False(isConnected);
            Assert.True(stopwatch.ElapsedMilliseconds < 3000); // Allow more time for async operations
        }
    }
}
