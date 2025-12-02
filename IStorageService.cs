using EbstoreShared;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace EbstoreAgent
{
    interface IStorageService
    {

        Storage Storage { get; }

        Map Map { get; }

        StorageMode StorageMode { get; }

        string RootPath { get; }

        Task<List<ObjectFileBase>> InventoryFiles(bool Recursive, bool GenerateManifest);

        Task<AgentResult> DownloadFile(string FileSystemObjectId, string InputFilename, string OutputFilename, bool MoveFile);

        Task<AgentResult> UploadFileAsync(string InputFilename, string OutputFilename, bool MoveFile);

        AgentResult UploadFile(string InputFilename, string OutputFilename, bool MoveFile);

        Task<AgentResult> DeleteFile(string FileSystemObjectId, string Filename);

        Task<AgentResult> CreateRedirect(ObjectFileBase ObjectFile);

    }

    public enum StorageMode
    {
        Intake, Output, Undefined
    }

    public class AgentResult
    {
        public AgentResult()
        {
            Success = true;
        }

        public bool Success { get; set; }
        public object ReturnValue { get; set; }
    }
}
