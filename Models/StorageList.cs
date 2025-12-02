using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Text;

namespace EbstoreAgent
{
    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public class StorageList
    {
        public Dictionary<string, Storage> Items = new Dictionary<string, Storage>();

        //-----------------------------------------------------------------------------
        public StorageList()
        {
        }

        //-----------------------------------------------------------------------------
        public StorageList(List<Dictionary<string, object>> StorageSettings)
        {
            foreach (Dictionary<string, object> i in StorageSettings)
            {
                Storage s = new Storage();

                s.Id = TryGet(i, "id") != null ? Utilities.GetStringValue(TryGet(i,"id").Value).ToLower() : null;
                s.Path = TryGet(i, "path") != null ? Utilities.GetStringValue(TryGet(i, "path").Value).Replace("\\", "/") : null;
                s.Region = TryGet(i, "region") != null ? Utilities.GetStringValue(TryGet(i, "region").Value) : null;
                s.ReadOnly = TryGet(i, "readonly") != null ? Utilities.GetBoolValue(TryGet(i, "readonly").Value) : true;
                s.Enabled = TryGet(i, "enabled") != null ? Utilities.GetBoolValue(TryGet(i, "enabled").Value) : true;
                s.MD5Hash = TryGet(i, "md5_hash") != null ? Utilities.GetBoolValue(TryGet(i, "md5_hash").Value) : false;
                s.Secret = TryGet(i, "secret") != null ? Utilities.GetStringValue(TryGet(i,"secret").Value) : null;
                s.Encrypt = TryGet(i, "encrypt") != null ? Utilities.GetBoolValue(TryGet(i,"encrypt").Value) : false;
                s.Credentials = TryGet(i, "credentials") != null ? Utilities.GetStringValue(TryGet(i, "credentials").Value) : null;

                s.UrlTemplate = TryGet(i, "url_template") != null ? Utilities.GetStringValue(TryGet(i, "url_template").Value) : null;

                //Remove trailing / character from path 

                if (s.Path != null)
                {
                    if (s.Path.EndsWith("/"))
                    {
                        s.Path = s.Path.Substring(0, s.Path.Length - 1);
                    }
                }
                
                //Object type enum
                string objectTypeString = TryGet(i, "object_type") != null ? Utilities.GetStringValue(TryGet(i, "object_type").Value) : null;
                switch (objectTypeString)
                {
                    case "file":
                        s.ObjectType = ObjectType.File;
                        break;
                    case "redirect":
                        s.ObjectType = ObjectType.Redirect;
                        break;
                    default:
                        s.ObjectType = ObjectType.File;
                        break;
                }

                //Service enum
                string serviceString = TryGet(i, "service") != null ? Utilities.GetStringValue(TryGet(i, "service").Value).ToLower() : null;
                switch (serviceString)
                {
                    case "smb":
                        s.Service = ServiceType.SMB;
                        break;
                    case "google-drive":
                        s.Service = ServiceType.GoogleDrive;
                        break;
                    case "s3":
                        s.Service = ServiceType.AmazonS3;
                        break;
                    case "youtube":
                        s.Service = ServiceType.YouTube;
                        break;
                    case "wasabi":
                        s.Service = ServiceType.Wasabi;
                        break;
                    case "ebstore":
                        s.Service = ServiceType.Ebstore;
                        break;
                    case "html-to-mods":    //added
                        s.Service = ServiceType.HTMLToMods;
                        break;
                    case "text":
                        s.Service = ServiceType.TextFile;
                        break;
                    default:
                        throw new Exception("Invalid or missing service type for storage id: " + s.Id);
                }

                //Validate id
                if (s.Id == null || s.Id == "")
                {
                    throw new Exception("[ERROR] Invalid configuation. Missing storage id value.");
                }
                else if (s.Id == "ebstore")
                {
                    throw new Exception("[ERROR] Invalid configuation. Cannot use 'ebstore' as a storage id value.");
                }

                Items.Add(s.Id, s);
            }
        }

        //-----------------------------------------------------------------------------
        public Storage FindById(string StorageId)
        {
            if (Items.ContainsKey(StorageId) && Items[StorageId].Enabled)
            {
                return Items[StorageId];
            }
            else
            {
                Console.WriteLine("[WARNING] Storage unit {0} not found or is disabled.", StorageId);
                return null;
            }
        }

        //-----------------------------------------------------------------------------
        public StorageList FindByIds(List<string> StorageIdList)
        {
            StorageList list = new StorageList();

            foreach (string id in StorageIdList)
            {
                Storage s = FindById(id);
                if (s != null && s.Enabled)
                {
                    list.Items.Add(id, s);
                }
            }
            return list;
        }


        //-----------------------------------------------------------------------------
        public StorageList FindByService(ServiceType StorageService)
        {
            StorageList list = new StorageList();

            foreach (Storage s in this.Items.Values)
            {
                if (s.Service == StorageService && s.Enabled)
                {
                    list.Items.Add(s.Id, s);
                }
            }
            return list;
        }

        //-----------------------------------------------------------------------------
        private ConfigurationSection TryGet(Dictionary<string, object> Dict, string Key)
        {
            try
            {
                if (Dict.ContainsKey(Key))
                {
                    return (ConfigurationSection)Dict[Key];
                }
                else
                {
                    return null;
                }
            }
            catch
            {
                return null;
            }
        }

    }

    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public class Storage
    {
        public string Id { get; set; }
        public ServiceType Service { get; set; }
        public string Path { get; set; }
        public string Region { get; set; }
        public string Secret { get; set; }
        public bool ReadOnly { get; set; }
        public bool Enabled { get; set; }
        public bool Encrypt { get; set; }
        public bool MD5Hash { get; set; }
        public string Credentials { get; set; }
        public string UrlTemplate { get; set; }
        public ObjectType ObjectType { get; set; }
    }

    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public enum ServiceType
    {
        SMB, GoogleDrive, AmazonS3, Wasabi, YouTube, Ebstore
            ,HTMLToMods, TextFile
            //added
    }

    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public enum ObjectType
    {
        File, Redirect
    }


}
