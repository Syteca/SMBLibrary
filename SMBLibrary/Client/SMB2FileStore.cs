/* Copyright (C) 2017-2024 Tal Aloni <tal.aloni.il@gmail.com>. All rights reserved.
 * Copyright (C) 2026 Syteca. All rights reserved.
 *
 * You can redistribute this program and/or modify it under the terms of
 * the GNU Lesser Public License as published by the Free Software Foundation,
 * either version 3 of the License, or (at your option) any later version.
 */

#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SMBLibrary.SMB2;

namespace SMBLibrary.Client
{
    public class SMB2FileStore : ISMBFileStoreAsync
    {
        private const int BytesPerCredit = 65536;

        private SMB2Client m_client;
        private uint m_treeID;
        private bool m_encryptShareData;

        public SMB2FileStore(SMB2Client client, uint treeID, bool encryptShareData)
        {
            m_client = client;
            m_treeID = treeID;
            m_encryptShareData = encryptShareData;
        }

        public async Task<(NTStatus status, object? handle, FileStatus fileStatus)> CreateFileAsync(string path, AccessMask desiredAccess, FileAttributes fileAttributes, ShareAccess shareAccess, CreateDisposition createDisposition, CreateOptions createOptions, SecurityContext? securityContext)
        {

            CreateRequest request = new CreateRequest();
            request.Name = path;
            request.DesiredAccess = desiredAccess;
            request.FileAttributes = fileAttributes;
            request.ShareAccess = shareAccess;
            request.CreateDisposition = createDisposition;
            request.CreateOptions = createOptions;
            request.ImpersonationLevel = ImpersonationLevel.Impersonation;
            await TrySendCommandAsync(request);

            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                if (response.Header.Status == NTStatus.STATUS_SUCCESS && response is CreateResponse)
                {
                    CreateResponse createResponse = ((CreateResponse)response);
                    return (response.Header.Status, createResponse.FileId, ToFileStatus(createResponse.CreateAction));
                }
                return (response.Header.Status, null, FileStatus.FILE_DOES_NOT_EXIST);
            }

            return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, null, FileStatus.FILE_DOES_NOT_EXIST);
        }

        public async Task<NTStatus> CloseFileAsync(object handle)
        {

            CloseRequest request = new CloseRequest();
            request.FileId = (FileID)handle;
            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                return response.Header.Status;
            }

            return connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT;
        }

        public async Task<(NTStatus status, byte[]? data)> ReadFileAsync(object handle, long offset, int maxCount)
        {

            ReadRequest request = new ReadRequest();
            request.Header.CreditCharge = (ushort)Math.Ceiling((double)maxCount / BytesPerCredit);
            request.FileId = (FileID)handle;
            request.Offset = (ulong)offset;
            request.ReadLength = (uint)maxCount;

            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                if (response.Header.Status == NTStatus.STATUS_SUCCESS && response is ReadResponse)
                {
                    return (response.Header.Status, ((ReadResponse)response).Data);
                }
                return (response.Header.Status, null);
            }

            return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, null);
        }

        public async Task<(NTStatus status, int numberOfBytesWritten)> WriteFileAsync(object handle, long offset, byte[] data)
        {

            WriteRequest request = new WriteRequest();
            request.Header.CreditCharge = (ushort)Math.Ceiling((double)data.Length / BytesPerCredit);
            request.FileId = (FileID)handle;
            request.Offset = (ulong)offset;
            request.Data = data;

            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                if (response.Header.Status == NTStatus.STATUS_SUCCESS && response is WriteResponse)
                {
                    return (response.Header.Status, (int)((WriteResponse)response).Count);
                }
                return (response.Header.Status, 0);
            }

            return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, 0);
        }

        public async Task<NTStatus> FlushFileBuffersAsync(object handle)
        {

            FlushRequest request = new FlushRequest();
            request.FileId = (FileID) handle;

            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                return response.Header.Status;
            }

            return connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT;
        }

        public Task<NTStatus> LockFileAsync(object handle, long byteOffset, long length, bool exclusiveLock)
        {

            throw new NotImplementedException();
        }

        public Task<NTStatus> UnlockFileAsync(object handle, long byteOffset, long length)
        {

            throw new NotImplementedException();
        }

        public async Task<(NTStatus status, List<QueryDirectoryFileInformation> result)> QueryDirectoryAsync(object handle, string fileName, FileInformationClass informationClass)
        {

            var result = new List<QueryDirectoryFileInformation>();
            QueryDirectoryRequest request = new QueryDirectoryRequest();
            request.Header.CreditCharge = (ushort)Math.Ceiling((double)m_client.MaxTransactSize / BytesPerCredit);
            request.FileInformationClass = informationClass;
            request.Reopen = true;
            request.FileId = (FileID)handle;
            request.OutputBufferLength = m_client.MaxTransactSize;
            request.FileName = fileName;

            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                while (response.Header.Status == NTStatus.STATUS_SUCCESS && response is QueryDirectoryResponse)
                {
                    List<QueryDirectoryFileInformation> page = ((QueryDirectoryResponse)response).GetFileInformationList(informationClass);
                    result.AddRange(page);
                    request.Reopen = false;
                    await TrySendCommandAsync(request);
                    var (nextResponse, nextConnectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
                    response = nextResponse;
                    connectionTerminated = nextConnectionTerminated;
                    if (response == null)
                    {
                        return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, result);
                    }
                }
                return (response.Header.Status, result);
            }

            return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, result);
        }

        public async Task<(NTStatus status, FileInformation result)> GetFileInformationAsync(object handle, FileInformationClass informationClass)
        {

            QueryInfoRequest request = new QueryInfoRequest();
            request.InfoType = InfoType.File;
            request.FileInformationClass = informationClass;
            request.OutputBufferLength = 4096;
            request.FileId = (FileID)handle;

            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                if (response.Header.Status == NTStatus.STATUS_SUCCESS && response is QueryInfoResponse)
                {
                    var result = ((QueryInfoResponse)response).GetFileInformation(informationClass);
                    return (response.Header.Status, result);
                }
                return (response.Header.Status, null);
            }

            return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, null);
        }

        public async Task<NTStatus> SetFileInformationAsync(object handle, FileInformation information)
        {

            SetInfoRequest request = new SetInfoRequest();
            request.InfoType = InfoType.File;
            request.FileInformationClass = information.FileInformationClass;
            request.FileId = (FileID)handle;
            request.SetFileInformation(information);

            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                return response.Header.Status;
            }

            return connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT;
        }

        public async Task<(NTStatus status, FileSystemInformation result)> GetFileSystemInformationAsync(FileSystemInformationClass informationClass)
        {

            var (status, fileHandle, _) = await CreateFileAsync(String.Empty
                , (AccessMask)DirectoryAccessMask.FILE_LIST_DIRECTORY |
                  (AccessMask)DirectoryAccessMask.FILE_READ_ATTRIBUTES | AccessMask.SYNCHRONIZE
                , 0
                , ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete
                , CreateDisposition.FILE_OPEN
                , CreateOptions.FILE_SYNCHRONOUS_IO_NONALERT | CreateOptions.FILE_DIRECTORY_FILE
                , null
            );
            if (status != NTStatus.STATUS_SUCCESS)
            {
                return (status, null);
            }

            var (resultStatus, result) = await GetFileSystemInformationAsync(fileHandle!, informationClass);
            await CloseFileAsync(fileHandle!);
            return (resultStatus, result);
        }

        public async Task<(NTStatus status, FileSystemInformation result)> GetFileSystemInformationAsync(object handle, FileSystemInformationClass informationClass)
        {

            QueryInfoRequest request = new QueryInfoRequest();
            request.InfoType = InfoType.FileSystem;
            request.FileSystemInformationClass = informationClass;
            request.OutputBufferLength = 4096;
            request.FileId = (FileID)handle;

            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                if (response.Header.Status == NTStatus.STATUS_SUCCESS && response is QueryInfoResponse)
                {
                    var result = ((QueryInfoResponse)response).GetFileSystemInformation(informationClass);
                    return (response.Header.Status, result);
                }
                return (response.Header.Status, null);
            }

            return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, null);
        }

        public Task<NTStatus> SetFileSystemInformationAsync(FileSystemInformation information)
        {

            throw new NotImplementedException();
        }

        public async Task<(NTStatus status, SecurityDescriptor result)> GetSecurityInformationAsync(object handle, SecurityInformation securityInformation)
        {

            QueryInfoRequest request = new QueryInfoRequest();
            request.InfoType = InfoType.Security;
            request.SecurityInformation = securityInformation;
            request.OutputBufferLength = 4096;
            request.FileId = (FileID)handle;

            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                if (response.Header.Status == NTStatus.STATUS_SUCCESS && response is QueryInfoResponse)
                {
                    var result = ((QueryInfoResponse)response).GetSecurityInformation();
                    return (response.Header.Status, result);
                }
                return (response.Header.Status, null);
            }

            return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, null);
        }

        public Task<NTStatus> SetSecurityInformationAsync(object handle, SecurityInformation securityInformation, SecurityDescriptor securityDescriptor)
        {

            return Task.FromResult(NTStatus.STATUS_NOT_SUPPORTED);
        }

        public Task<(NTStatus status, object ioRequest)> NotifyChangeAsync(object handle, NotifyChangeFilter completionFilter, bool watchTree, int outputBufferSize, OnNotifyChangeCompleted onNotifyChangeCompleted, object context)
        {

            throw new NotImplementedException();
        }

        public Task<NTStatus> CancelAsync(object ioRequest)
        {

            throw new NotImplementedException();
        }

        public async Task<(NTStatus status, byte[] output)> DeviceIOControlAsync(object handle, uint ctlCode, byte[] input, int maxOutputLength)
        {

            IOCtlRequest request = new IOCtlRequest();
            request.Header.CreditCharge = (ushort)Math.Ceiling((double)maxOutputLength / BytesPerCredit);
            request.CtlCode = ctlCode;
            request.IsFSCtl = true;
            request.FileId = (FileID)handle;
            request.Input = input;
            request.MaxOutputResponse = (uint)maxOutputLength;
            await TrySendCommandAsync(request);
            var (response, connectionTerminated) = await m_client.WaitForCommand2Async(request.MessageID);
            if (response != null)
            {
                if ((response.Header.Status == NTStatus.STATUS_SUCCESS || response.Header.Status == NTStatus.STATUS_BUFFER_OVERFLOW) && response is IOCtlResponse)
                {
                    return (response.Header.Status, ((IOCtlResponse)response).Output);
                }
                return (response.Header.Status, null);
            }

            return (connectionTerminated ? NTStatus.STATUS_INVALID_SMB : NTStatus.STATUS_IO_TIMEOUT, null);
        }

        public async Task<NTStatus> DisconnectAsync()
        {

            TreeDisconnectRequest request = new TreeDisconnectRequest();
            await TrySendCommandAsync(request);
            SMB2Command? response = await m_client.WaitForCommandAsync(request.MessageID);
            if (response != null)
            {
                return response.Header.Status;
            }

            return NTStatus.STATUS_INVALID_SMB;
        }

        private async Task TrySendCommandAsync(SMB2Command request)
        {
            request.Header.TreeID = m_treeID;
            if (!m_client.IsConnected)
            {
                throw new InvalidOperationException("The client is no longer connected");
            }
            await m_client.TrySendCommandAsync(request, m_encryptShareData);
        }

        public uint MaxReadSize
        {
            get
            {
                return m_client.MaxReadSize;
            }
        }

        public uint MaxWriteSize
        {
            get
            {
                return m_client.MaxWriteSize;
            }
        }

        private static FileStatus ToFileStatus(CreateAction createAction)
        {
            switch (createAction)
            {
                case CreateAction.FILE_SUPERSEDED:
                    return FileStatus.FILE_SUPERSEDED;
                case CreateAction.FILE_OPENED:
                    return FileStatus.FILE_OPENED;
                case CreateAction.FILE_CREATED:
                    return FileStatus.FILE_CREATED;
                case CreateAction.FILE_OVERWRITTEN:
                    return FileStatus.FILE_OVERWRITTEN;
                default:
                    return FileStatus.FILE_OPENED;
            }
        }
    }
}
