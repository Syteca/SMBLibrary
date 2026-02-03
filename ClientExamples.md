# SMBLibrary Client Examples (Async API)

**⚠️ Important:** Version 1.5.5.1-syteca1 removed all synchronous methods. All APIs now use async/await.

## Login and List Shares

```cs
using SMBLibrary;
using SMBLibrary.Client;

SMB2Client client = new SMB2Client();
ConnectResult connectResult = await client.ConnectAsync(IPAddress.Parse("192.168.1.11"), SMBTransportType.DirectTCPTransport);
if (connectResult.IsSuccess)
{
    NTStatus status = await client.LoginAsync(String.Empty, "Username", "Password");
    if (status == NTStatus.STATUS_SUCCESS)
    {
        var (listStatus, shares) = await client.ListSharesAsync();
        if (listStatus == NTStatus.STATUS_SUCCESS)
        {
            foreach (string share in shares)
            {
                Console.WriteLine(share);
            }
        }
        await client.LogoffAsync();
    }
    await client.DisconnectAsync();
}
```

## Connect to Share and List Files

```cs
var (treeConnectStatus, fileStore) = await client.TreeConnectAsync("Shared");
if (treeConnectStatus == NTStatus.STATUS_SUCCESS && fileStore != null)
{
    var (createStatus, directoryHandle, fileStatus) = await fileStore.CreateFileAsync(
        String.Empty, 
        AccessMask.GENERIC_READ, 
        FileAttributes.Directory, 
        ShareAccess.Read | ShareAccess.Write, 
        CreateDisposition.FILE_OPEN, 
        CreateOptions.FILE_DIRECTORY_FILE, 
        null);
        
    if (createStatus == NTStatus.STATUS_SUCCESS)
    {
        var (queryStatus, fileList) = await fileStore.QueryDirectoryAsync(
            directoryHandle, 
            "*", 
            FileInformationClass.FileDirectoryInformation);
            
        if (queryStatus == NTStatus.STATUS_SUCCESS)
        {
            foreach (QueryDirectoryFileInformation file in fileList)
            {
                Console.WriteLine($"{file.FileName} - {file.EndOfFile} bytes");
            }
        }
        await fileStore.CloseFileAsync(directoryHandle);
    }
    await fileStore.DisconnectAsync();
}
```

## Read File

```cs
var (treeConnectStatus, fileStore) = await client.TreeConnectAsync("Shared");
if (treeConnectStatus == NTStatus.STATUS_SUCCESS && fileStore != null)
{
    var (createStatus, fileHandle, fileStatus) = await fileStore.CreateFileAsync(
        @"Folder\File.txt", 
        AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, 
        FileAttributes.Normal, 
        ShareAccess.Read, 
        CreateDisposition.FILE_OPEN, 
        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, 
        null);
        
    if (createStatus == NTStatus.STATUS_SUCCESS)
    {
        var (readStatus, data) = await fileStore.ReadFileAsync(fileHandle, 0, 4096);
        if (readStatus == NTStatus.STATUS_SUCCESS)
        {
            // Process data
            string content = System.Text.Encoding.UTF8.GetString(data);
            Console.WriteLine(content);
        }
        await fileStore.CloseFileAsync(fileHandle);
    }
    await fileStore.DisconnectAsync();
}
```

## Read Large File to End

```cs
var (treeConnectStatus, fileStore) = await client.TreeConnectAsync("Shared");
if (treeConnectStatus == NTStatus.STATUS_SUCCESS && fileStore != null)
{
    var (createStatus, fileHandle, fileStatus) = await fileStore.CreateFileAsync(
        "IMG_20190109_174446.jpg", 
        AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE, 
        FileAttributes.Normal, 
        ShareAccess.Read, 
        CreateDisposition.FILE_OPEN, 
        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, 
        null);
        
    if (createStatus == NTStatus.STATUS_SUCCESS)
    {
        using (MemoryStream stream = new MemoryStream())
        {
            long bytesRead = 0;
            while (true)
            {
                var (readStatus, data) = await fileStore.ReadFileAsync(fileHandle, bytesRead, 65536);
                
                if (readStatus != NTStatus.STATUS_SUCCESS && readStatus != NTStatus.STATUS_END_OF_FILE)
                {
                    throw new Exception($"Failed to read from file: {readStatus}");
                }
                
                if (readStatus == NTStatus.STATUS_END_OF_FILE || data.Length == 0)
                {
                    break;
                }
                
                bytesRead += data.Length;
                await stream.WriteAsync(data, 0, data.Length);
            }
            
            // stream now contains the complete file
            Console.WriteLine($"Read {bytesRead} bytes");
        }
        await fileStore.CloseFileAsync(fileHandle);
    }
    await fileStore.DisconnectAsync();
}
```

## Create File and Write

```cs
var (treeConnectStatus, fileStore) = await client.TreeConnectAsync("Shared");
if (treeConnectStatus == NTStatus.STATUS_SUCCESS && fileStore != null)
{
    var (createStatus, fileHandle, fileStatus) = await fileStore.CreateFileAsync(
        "NewFile.txt", 
        AccessMask.GENERIC_WRITE | AccessMask.SYNCHRONIZE, 
        FileAttributes.Normal, 
        ShareAccess.None, 
        CreateDisposition.FILE_CREATE, 
        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, 
        null);
        
    if (createStatus == NTStatus.STATUS_SUCCESS)
    {
        byte[] data = System.Text.Encoding.UTF8.GetBytes("Hello World!");
        var (writeStatus, numberOfBytesWritten) = await fileStore.WriteFileAsync(fileHandle, 0, data);
        
        if (writeStatus != NTStatus.STATUS_SUCCESS)
        {
            throw new Exception($"Failed to write to file: {writeStatus}");
        }
        
        Console.WriteLine($"Wrote {numberOfBytesWritten} bytes");
        await fileStore.CloseFileAsync(fileHandle);
    }
    await fileStore.DisconnectAsync();
}
```

## Write Large File

```cs
var (treeConnectStatus, fileStore) = await client.TreeConnectAsync("Shared");
if (treeConnectStatus != NTStatus.STATUS_SUCCESS || fileStore == null)
{
    throw new Exception($"Failed to connect to share: {treeConnectStatus}");
}

string localFilePath = @"C:\Image.jpg";
string remoteFilePath = "NewFile.jpg";

using (FileStream localFileStream = new FileStream(localFilePath, FileMode.Open, FileAccess.Read))
{
    var (createStatus, fileHandle, fileStatus) = await fileStore.CreateFileAsync(
        remoteFilePath, 
        AccessMask.GENERIC_WRITE | AccessMask.SYNCHRONIZE, 
        FileAttributes.Normal, 
        ShareAccess.None, 
        CreateDisposition.FILE_CREATE, 
        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, 
        null);
        
    if (createStatus == NTStatus.STATUS_SUCCESS)
    {
        long writeOffset = 0;
        byte[] buffer = new byte[65536]; // 64KB chunks
        
        while (localFileStream.Position < localFileStream.Length)
        {
            int bytesRead = await localFileStream.ReadAsync(buffer, 0, buffer.Length);
            byte[] dataToWrite = bytesRead < buffer.Length ? buffer[..bytesRead] : buffer;
            
            var (writeStatus, numberOfBytesWritten) = await fileStore.WriteFileAsync(fileHandle, writeOffset, dataToWrite);
            
            if (writeStatus != NTStatus.STATUS_SUCCESS)
            {
                throw new Exception($"Failed to write to file: {writeStatus}");
            }
            
            writeOffset += bytesRead;
        }
        
        Console.WriteLine($"Wrote {writeOffset} bytes total");
        await fileStore.CloseFileAsync(fileHandle);
    }
}

await fileStore.DisconnectAsync();
```

## Delete File

```cs
var (treeConnectStatus, fileStore) = await client.TreeConnectAsync("Shared");
if (treeConnectStatus == NTStatus.STATUS_SUCCESS && fileStore != null)
{
    var (createStatus, fileHandle, fileStatus) = await fileStore.CreateFileAsync(
        "DeleteMe.txt", 
        AccessMask.GENERIC_WRITE | AccessMask.DELETE | AccessMask.SYNCHRONIZE, 
        FileAttributes.Normal, 
        ShareAccess.None, 
        CreateDisposition.FILE_OPEN, 
        CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, 
        null);
        
    if (createStatus == NTStatus.STATUS_SUCCESS)
    {
        FileDispositionInformation fileDispositionInformation = new FileDispositionInformation 
        { 
            DeletePending = true 
        };
        
        NTStatus setInfoStatus = await fileStore.SetFileInformationAsync(fileHandle, fileDispositionInformation);
        bool deleteSucceeded = (setInfoStatus == NTStatus.STATUS_SUCCESS);
        
        await fileStore.CloseFileAsync(fileHandle);
        Console.WriteLine($"Delete {(deleteSucceeded ? "succeeded" : "failed")}");
    }
    await fileStore.DisconnectAsync();
}
```

## Migration from Synchronous API

If you're upgrading from an older version:

| Old (Sync) | New (Async) |
|------------|-------------|
| `client.Connect(...)` | `await client.ConnectAsync(...)` |
| `client.Login(...)` | `await client.LoginAsync(...)` |
| `client.Logoff()` | `await client.LogoffAsync()` |
| `client.Disconnect()` | `await client.DisconnectAsync()` |
| `client.TreeConnect("share", out status)` | `var (status, store) = await client.TreeConnectAsync("share")` |
| `store.CreateFile(out handle, out status, ...)` | `var (status, handle, fileStatus) = await store.CreateFileAsync(...)` |
| `store.ReadFile(out data, handle, ...)` | `var (status, data) = await store.ReadFileAsync(handle, ...)` |
| `store.WriteFile(out written, handle, ...)` | `var (status, written) = await store.WriteFileAsync(handle, ...)` |
| `store.CloseFile(handle)` | `await store.CloseFileAsync(handle)` |
| `store.Disconnect()` | `await store.DisconnectAsync()` |

All methods now:
- Return `Task` or `Task<T>`
- Use tuples for multiple return values instead of `out` parameters
- Must be awaited
- Your calling code must be async
