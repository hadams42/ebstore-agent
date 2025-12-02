using System.Data.SQLite;
using System;
using System.Collections.Generic;
using System.Text;
using System.Data;
using EbstoreShared;

namespace EbstoreAgent
{
    public class DataAccess : IDisposable
    {
        public SQLiteConnection _DbConnection = null;
        private bool disposedValue;

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public DataAccess(bool OpenConnection=true)
        {
            if (OpenConnection)
            {
                OpenDb();
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void CreateDatabase()
        {
            SQLiteConnection.CreateFile(Settings.SqlLitePath);
            
            using (SQLiteConnection dbConnection = new SQLiteConnection())
            {
                dbConnection.ConnectionString = "Data Source=" + Settings.SqlLitePath + ";";
                dbConnection.Open();

                string commandText = @"
			        CREATE TABLE IF NOT EXISTS ""ObjectFile"" (
				        ""Hash""	TEXT,
				        ""ETag""	TEXT,
				        ""Filename""	TEXT,
				        ""Length""	INTEGER,
				        ""LastWriteTimeUtc""	TEXT,
				        ""ObjectId""	TEXT,
				        ""Url""	TEXT,
				        ""IsSynced""	INTEGER DEFAULT 0,
				        ""StorageId""	TEXT
			        );
			        CREATE INDEX IF NOT EXISTS ""IX_Hash"" ON ""ObjectFile"" (
				        ""Hash""
			        );
			        CREATE UNIQUE INDEX IF NOT EXISTS ""IX_Filename"" ON ""ObjectFile"" (
				        ""Filename"",""StorageId""
			        );
		        ";

                using (var transaction = dbConnection.BeginTransaction())
                {
                    var insertCommand = dbConnection.CreateCommand();
                    insertCommand.Transaction = transaction;
                    insertCommand.CommandText = commandText;
                    insertCommand.ExecuteNonQuery();
                    transaction.Commit();
                }
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void OpenDb()
        {
            _DbConnection = new SQLiteConnection();
            _DbConnection.ConnectionString = "Data Source=" + Settings.SqlLitePath + ";";
            _DbConnection.Open();
        }


        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void CloseDb()
        {
            _DbConnection.Close();
            _DbConnection.Dispose();
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void MergeObjectFile(ObjectFileBase ObjectFile)
        {
            List<ObjectFileBase> ObjectFileList = new List<ObjectFileBase>();
            ObjectFileList.Add(ObjectFile);
            MergeObjectFile(ObjectFileList);
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void MergeObjectFile(List<ObjectFileBase> ObjectFileList)
        {
            using (SQLiteTransaction transaction = _DbConnection.BeginTransaction())
            {
                try
                {
                    string commandText = @"INSERT INTO ObjectFile (Hash, ETag, Filename, Length, LastWriteTimeUtc, ObjectId, StorageId, Url) 
                                           SELECT $Hash, $ETag, $Filename, $Length, $LastWriteTimeUtc, $Objectid, $StorageId, $Url
                                           WHERE NOT EXISTS (SELECT 1 FROM ObjectFile WHERE Filename = $Filename AND StorageId = $StorageId);
                                           UPDATE ObjectFile  
                                           SET Hash = $Hash,
                                               ETag = $ETag,
                                               Filename = $Filename, 
                                               Length = $Length, 
                                               LastWriteTimeUtc = $LastWriteTimeUtc, 
                                               ObjectId = $ObjectId, 
                                               StorageId = $StorageId, 
                                                Url = $Url
                                           WHERE Filename = $Filename AND StorageId = $StorageId;
                                           ";

                    foreach (ObjectFileBase of in ObjectFileList)
                    {
                        using (SQLiteCommand updateCommand = new SQLiteCommand(commandText, _DbConnection, transaction))
                        {
                            updateCommand.Parameters.AddWithValue("$Hash", of.Hash);
                            updateCommand.Parameters.AddWithValue("$ETag", of.ETag);
                            updateCommand.Parameters.AddWithValue("$Filename", of.Filename);
                            updateCommand.Parameters.AddWithValue("$Length", of.Length);
                            updateCommand.Parameters.AddWithValue("$LastWriteTimeUtc", of.LastWriteTimeUtc.ToString("o"));
                            updateCommand.Parameters.AddWithValue("$Objectid", of.ObjectId);
                            updateCommand.Parameters.AddWithValue("$StorageId", of.StorageId);
                            updateCommand.Parameters.AddWithValue("$Url", of.Url);
                            updateCommand.ExecuteNonQuery();
                        }
                        Console.Write(".");
                    }
                    transaction.Commit();
                }
                catch(Exception ex)
                {
                    transaction.Rollback();
                    throw ex;
                }
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public List<ObjectFileBase> ReadExpiredFiles(string IntakeStorageId, string OutputStorageId, string ExpirationDate)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            //Retrieve list of file objects to send
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandText = @"SELECT Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url 
                                    FROM ObjectFile f 
                                    WHERE f.StorageId = $IntakeStorageId 
                                        AND EXISTS (SELECT 1 FROM ObjectFile x where x.StorageId = $OutputStorageId and x.ObjectId =  f.ObjectId) 
                                        AND f.LastWriteTimeUtc < $ExpirationDate";
                fmd.Prepare();
                fmd.CommandType = CommandType.Text;
                fmd.Parameters.AddWithValue("$IntakeStorageId", IntakeStorageId);
                fmd.Parameters.AddWithValue("$OutputStorageId", OutputStorageId);
                fmd.Parameters.AddWithValue("$ExpirationDate", ExpirationDate);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.FileSystemObjectId = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    fileList.Add(o);
                }
            }
            return fileList;
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public List<ObjectFileBase> ReadOrphanedOutputFiles(string IntakeStorageId, string OutputStorageId)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            //Retrieve list of file objects to send
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandText = @"SELECT Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url 
                                    FROM ObjectFile f 
                                    WHERE f.StorageId = $OutputStorageId 
                                        AND NOT EXISTS (SELECT 1 FROM ObjectFile x where x.StorageId = $IntakeStorageId and x.ObjectId =  f.ObjectId)";
                fmd.Prepare();
                fmd.CommandType = CommandType.Text;
                fmd.Parameters.AddWithValue("$IntakeStorageId", IntakeStorageId);
                fmd.Parameters.AddWithValue("$OutputStorageId", OutputStorageId);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.FileSystemObjectId = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    fileList.Add(o);
                }
            }
            return fileList;
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public List<ObjectFileBase> ReadFileList(string StorageId)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            //Retrieve list of file objects to send
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandText = @"SELECT Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url FROM ObjectFile WHERE StorageId = $StorageId";
                fmd.Prepare();
                fmd.CommandType = CommandType.Text;
                fmd.Parameters.AddWithValue("$StorageId", StorageId);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    fileList.Add(o);
                }
            }
            return fileList;
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public List<ObjectFileBase> ReadFileListByPath(string Path, string StorageId)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            //Retrieve list of file objects to send
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandType = CommandType.Text;
                fmd.CommandText = @"SELECT Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url 
                                    FROM ObjectFile
                                    WHERE Filename LIKE $path AND StorageId = $StorageId
                                    ";
                fmd.Prepare();
                fmd.Parameters.AddWithValue("$path", Path + '%');
                fmd.Parameters.AddWithValue("$StorageId", StorageId);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    fileList.Add(o);
                }
            }
            return fileList;
        }


        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public ObjectFileBase ReadFileByFilename(string Filename, string StorageId)
        {
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandText = @"SELECT Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url 
                                    FROM ObjectFile WHERE Filename = $filename AND StorageId = $StorageId LIMIT 1";
                fmd.Prepare();
                fmd.Parameters.AddWithValue("$filename", Filename);
                fmd.Parameters.AddWithValue("$StorageId", StorageId);
                fmd.CommandType = CommandType.Text;
                SQLiteDataReader r = fmd.ExecuteReader();

                if (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    return o;
                }
                else
                {
                    return null;
                }
            }
        }


        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public List<ObjectFileBase> ReadFileListByObjectId(int ObjectId, string StorageId)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            //Retrieve list of file objects to send
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandType = CommandType.Text;
                fmd.CommandText = @"SELECT Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url 
                                    FROM ObjectFile
                                    WHERE ObjectId LIKE $objectid AND StorageId = $StorageId
                                    ";
                fmd.Prepare();
                fmd.Parameters.AddWithValue("$objectid", ObjectId.ToString());
                fmd.Parameters.AddWithValue("$StorageId", StorageId);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    fileList.Add(o);
                }
            }
            return fileList;
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public ObjectFileBase ReadFileByHash(string Hash, string StorageId)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            //Retrieve list of file objects to send
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandType = CommandType.Text;
                fmd.CommandText = @"SELECT TOP 1 Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url 
                                    FROM ObjectFile
                                    WHERE Hash = $hash AND StorageId = $StorageId
                                    ";
                fmd.Prepare();
                fmd.Parameters.AddWithValue("$hash", Hash);
                fmd.Parameters.AddWithValue("$StorageId", StorageId);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    fileList.Add(o);
                }
            }
            if (fileList.Count > 0)
            {
                return fileList[0];
            }
            else
            {
                return null;
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public List<ObjectFileBase> ReadFileListByHash(string Hash, string StorageId)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            //Retrieve list of file objects to send
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandType = CommandType.Text;
                fmd.CommandText = @"SELECT Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url 
                                    FROM ObjectFile
                                    WHERE Hash = $hash AND StorageId = $StorageId
                                    ";
                fmd.Prepare();
                fmd.Parameters.AddWithValue("$hash", Hash);
                fmd.Parameters.AddWithValue("$StorageId", StorageId);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    fileList.Add(o);
                }
            }
            return fileList;
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void SetSyncFlags(string Filename, string StorageId)
        {
            using (var transaction = _DbConnection.BeginTransaction())
            {
                var c = _DbConnection.CreateCommand();
                c.Transaction = transaction;
                c.CommandText = "UPDATE ObjectFile SET IsSynced = 1 WHERE Filename = $filename AND StorageId = $StorageId";
                c.Prepare();
                c.Parameters.AddWithValue("$filename", Filename);
                c.Parameters.AddWithValue("$StorageId", StorageId);
                c.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void ClearSyncFlags(string StorageId)
        {
            using (var transaction = _DbConnection.BeginTransaction())
            {
                var c = _DbConnection.CreateCommand();
                c.Transaction = transaction;
                c.CommandText = "UPDATE ObjectFile SET IsSynced = 0 WHERE StorageId = $StorageId";
                c.Prepare();
                c.Parameters.AddWithValue("$StorageId", StorageId);
                c.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public List<ObjectFileBase> ReadPendingSync(string StorageId)
        {
            List<ObjectFileBase> fileList = new List<ObjectFileBase>();

            //Retrieve list of file objects to send
            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandText = @"SELECT Filename, StorageId, Length, Hash, ETag, LastWriteTimeUtc, ObjectId, Url
                                    FROM ObjectFile WHERE IsSynced = 0 AND StorageId = $StorageId LIMIT " + Settings.SyncBatchSize.ToString();
                fmd.Prepare();
                fmd.CommandType = CommandType.Text;
                fmd.Parameters.AddWithValue("$StorageId", StorageId);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    ObjectFileBase o = new ObjectFileBase();
                    o.Filename = Utilities.GetStringValue(r["Filename"]);
                    o.StorageId = Utilities.GetStringValue(r["StorageId"]);
                    o.Length = Utilities.GetLongValue(r["Length"]);
                    o.Hash = Utilities.GetStringValue(r["Hash"]);
                    o.ETag = Utilities.GetStringValue(r["ETag"]);
                    o.ObjectId = Utilities.GetStringValue(r["ObjectId"]);
                    o.Url = Utilities.GetStringValue(r["Url"]);
                    o.LastWriteTimeUtc = Utilities.GetDateTimeValue(r["LastWriteTimeUtc"]);
                    fileList.Add(o);
                }
            }

            return fileList;
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public int ReadPendingSyncCount(string StorageId)
        {
            int PendingSyncCount = 0;

            using (SQLiteCommand fmd = _DbConnection.CreateCommand())
            {
                fmd.CommandText = @"SELECT COUNT(*) AS PendingSyncCount FROM ObjectFile WHERE IsSynced = 0 AND StorageId = $StorageId";
                fmd.Prepare();
                fmd.CommandType = CommandType.Text;
                fmd.Parameters.AddWithValue("$StorageId", StorageId);
                SQLiteDataReader r = fmd.ExecuteReader();

                while (r.Read())
                {
                    PendingSyncCount = Utilities.GetIntValue(r["PendingSyncCount"]);
                    break;
                }
            }

            return PendingSyncCount;
        }



        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void DeleteObjectFiles(string StorageId)
        {
            using (var transaction = _DbConnection.BeginTransaction())
            {
                var deleteCommand = _DbConnection.CreateCommand();
                deleteCommand.Transaction = transaction;
                deleteCommand.CommandText = "DELETE FROM ObjectFile WHERE StorageId = $StorageId";
                deleteCommand.Parameters.AddWithValue("$StorageId", StorageId);
                deleteCommand.ExecuteNonQuery();
                transaction.Commit();
            }
        }


        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void DeleteObjectFile(string Filename, string StorageId)
        {
            using (var transaction = _DbConnection.BeginTransaction())
            {
                var deleteCommand = _DbConnection.CreateCommand();
                deleteCommand.Transaction = transaction;
                deleteCommand.CommandText = "DELETE FROM ObjectFile WHERE Filename = $filename AND StorageId = $StorageId";
                deleteCommand.Parameters.AddWithValue("$filename", Filename);
                deleteCommand.Parameters.AddWithValue("$StorageId", StorageId);
                deleteCommand.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void SetPragmas()
        {
            using (var transaction = _DbConnection.BeginTransaction())
            {
                var deleteCommand = _DbConnection.CreateCommand();
                deleteCommand.Transaction = transaction;
                deleteCommand.CommandText = "PRAGMA journal_mode('off')";
                deleteCommand.ExecuteNonQuery();
                transaction.Commit();
            }
        }


        //----------------------------------------------------------------------------------------------------------
        //----------------------------------------------------------------------------------------------------------
        public void DeleteObjectFileByHash(string Hash, string StorageId)
        {
            using (var transaction = _DbConnection.BeginTransaction())
            {
                var deleteCommand = _DbConnection.CreateCommand();
                deleteCommand.Transaction = transaction;
                deleteCommand.CommandText = "DELETE FROM ObjectFile WHERE Hash = $hash AND StorageId = $StorageId";
                deleteCommand.Parameters.AddWithValue("$hash", Hash);
                deleteCommand.Parameters.AddWithValue("$StorageId", StorageId);
                deleteCommand.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    if (_DbConnection != null && _DbConnection.State != ConnectionState.Closed)
                    {
                        _DbConnection.Close();
                    }
                }

                _DbConnection = null;
                disposedValue = true;
            }
        }

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
