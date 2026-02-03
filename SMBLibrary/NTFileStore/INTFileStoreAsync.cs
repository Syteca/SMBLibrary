/* Copyright (C) 2017 Tal Aloni <tal.aloni.il@gmail.com>. All rights reserved.
 * Copyright (C) 2026 Syteca. All rights reserved.
 *
 * You can redistribute this program and/or modify it under the terms of
 * the GNU Lesser Public License as published by the Free Software Foundation,
 * either version 3 of the License, or (at your option) any later version.
 */

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Utilities;

namespace SMBLibrary
{
    /// <summary>
    /// A file store (a.k.a. object store) interface to allow access to a file system or a named pipe in an NT-like manner dictated by the SMB protocol.
    /// </summary>
    public interface INTFileStoreAsync
    {
        Task<(NTStatus status, object? handle, FileStatus fileStatus)> CreateFileAsync(string path, AccessMask desiredAccess, FileAttributes fileAttributes, ShareAccess shareAccess, CreateDisposition createDisposition, CreateOptions createOptions, SecurityContext? securityContext);

        Task<NTStatus> CloseFileAsync(object handle);

        Task<(NTStatus status, byte[]? data)> ReadFileAsync(object handle, long offset, int maxCount);

        Task<(NTStatus status, int numberOfBytesWritten)> WriteFileAsync(object handle, long offset, byte[] data);

        Task<NTStatus> FlushFileBuffersAsync(object handle);

        Task<NTStatus> LockFileAsync(object handle, long byteOffset, long length, bool exclusiveLock);

        Task<NTStatus> UnlockFileAsync(object handle, long byteOffset, long length);

        Task<(NTStatus status, List<QueryDirectoryFileInformation> result)> QueryDirectoryAsync(object handle, string fileName, FileInformationClass informationClass);

        Task<(NTStatus status, FileInformation result)> GetFileInformationAsync(object handle, FileInformationClass informationClass);

        Task<NTStatus> SetFileInformationAsync(object handle, FileInformation information);

        Task<(NTStatus status, FileSystemInformation result)> GetFileSystemInformationAsync(FileSystemInformationClass informationClass);

        Task<NTStatus> SetFileSystemInformationAsync(FileSystemInformation information);

        Task<(NTStatus status, SecurityDescriptor result)> GetSecurityInformationAsync(object handle, SecurityInformation securityInformation);

        Task<NTStatus> SetSecurityInformationAsync(object handle, SecurityInformation securityInformation, SecurityDescriptor securityDescriptor);

        /// <summary>
        /// Monitor the contents of a directory (and its subdirectories) by using change notifications.
        /// When something changes within the directory being watched this operation is completed.
        /// </summary>
        /// <returns>
        /// STATUS_PENDING - The directory is being watched, change notification will be provided using callback method.
        /// STATUS_NOT_SUPPORTED - The underlying object store does not support change notifications.
        /// STATUS_INVALID_HANDLE - The handle supplied is invalid.
        /// </returns>
        Task<(NTStatus status, object ioRequest)> NotifyChangeAsync(object handle, NotifyChangeFilter completionFilter, bool watchTree, int outputBufferSize, OnNotifyChangeCompleted onNotifyChangeCompleted, object context);

        Task<NTStatus> CancelAsync(object ioRequest);

        Task<(NTStatus status, byte[] output)> DeviceIOControlAsync(object handle, uint ctlCode, byte[] input, int maxOutputLength);
    }
}
