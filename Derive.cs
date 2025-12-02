using EbstoreShared;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Net;
using System.Threading.Tasks;

namespace EbstoreAgent
{
    public class Derive : IDisposable
    {
        private bool disposedValue;

        //-----------------------------------------------------------------------------------------------------
        //-----------------------------------------------------------------------------------------------------
        public async Task Execute()
        {
            //Process all upload maps
            foreach (Map map in Settings.FileMaps.FindByDirection(MapList.MapDirection.Upload))
            {

                foreach (Storage s in map.IntakeList.Items.Values)
                {

                    DateTime lastAutoRefresh = DateTime.MinValue;

                    string queueJson = null;

                    //Retrieve a list of derivatives to create
                    using (WebClient wc = new WebClient())
                    {
                        wc.Proxy = null;
                        queueJson = wc.DownloadString(Settings.DerivativeUrlTemplate);
                    }

                    //If queue is not empty, then process derivatives
                    if (queueJson != null && queueJson != "" && queueJson != "[]")
                    {
                        List<DerivativeMessage> queue = JsonConvert.DeserializeObject<List<DerivativeMessage>>(queueJson);

                        //Loop through the list of messages
                        foreach (DerivativeMessage m in queue)
                        {
                            if (m.Command.ToLower() == "derive")
                            {
                                ObjectFileBase objectFile = Settings.DataAccess.ReadFileByHash(m.Hash, s.Id);

                                //If filename is returned and exists
                                if (objectFile != null && objectFile.Filename != null && objectFile.Filename != "" && File.Exists(objectFile.Filename))
                                {
                                    //Update derivative filename to include full output path
                                    m.DerivativeFilename = Path.Combine(Path.GetDirectoryName(objectFile.Filename), m.DerivativeFilename);

                                    //Call script
                                    bool scriptResult = await CreateDerivative(m, objectFile);

                                    //Detect if derivative file exists now
                                    if (File.Exists(m.DerivativeFilename))
                                    {
                                        //Perform partial sync with server 
                                        FileInfo fi = new FileInfo(m.DerivativeFilename);

                                        ObjectFileBase o = new ObjectFileBase();
                                        o.Filename = m.DerivativeFilename;
                                        o.StorageId = s.Id;
                                        o.Length = fi.Length;
                                        o.Hash = Utilities.CalculateMD5(m.DerivativeFilename);
                                        o.LastWriteTimeUtc = fi.LastWriteTimeUtc;
                                        o.ObjectId = m.ObjectId;

                                        //Save file to database
                                        Settings.DataAccess.MergeObjectFile(o);

                                        //Sync this single file 
                                        List<ObjectFileBase> syncList = new List<ObjectFileBase>();
                                        syncList.Add(o);

                                        using (Inventory inventory = new Inventory())
                                        {
                                            await inventory.Sync(syncList);
                                        }
                                        Console.WriteLine("[SUCCESS]");
                                    }
                                    else
                                    {
                                        Console.WriteLine("[FAILED]");
                                    }
                                }
                            }

                        }
                    }
                }
            }
        }

        //-----------------------------------------------------------------------------------------------------
        //-----------------------------------------------------------------------------------------------------
        private async Task<bool> CreateDerivative(DerivativeMessage message, ObjectFileBase objectFile)
        {
            try
            {
                Console.WriteLine("Attempting to create: " + message.DerivativeFilename);

                Utilities.ScriptResult result = Utilities.RunPythonScript(message.Script, 
                    new {
                        objectFile.Filename,
                        message.ObjectFileType,
                        message.DerivativeFilename,
                        message.DerivativeFileType,
                        message.ObjectId
                    });

                Console.WriteLine("[" + (result.ScriptOutput.Success == true ? "SUCCESS" : "ERROR") + "] " +  result.ScriptOutput.Message);

                return await Task.FromResult(result.ScriptOutput.Success);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[ERROR] Cannot create " + message.DerivativeFilename + " FROM " + message.Filename + " Error: " + ex.Message);
                return await Task.FromResult(false);
            }

        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    // TODO: dispose managed state (managed objects)
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~Derive()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
