using EbstoreShared;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace EbstoreAgent
{
    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public class MapList
    {

        public enum MapDirection
        {
            Download, Upload, FileSync, Delete
        }

        public List<Map> AllItems = new List<Map>();

        //-----------------------------------------------------------------------------
        public MapList()
        {
        }

        //-----------------------------------------------------------------------------
        public MapList(List<Dictionary<string, object>> MapSettings, MapType mapType)
        {
            foreach (Dictionary<string, object> i in MapSettings)
            {
                try
                {
                    Map m = new Map(mapType);
                    m.Enabled = TryGet(i, "enabled") != null ? Utilities.GetBoolValue(Utilities.GetStringValue(TryGetValue(i, "enabled"))) : false;

                    if (m.Enabled == false) continue;

                    m.IntakeList = i.ContainsKey("intake") ? Settings.Storage.FindByIds(SettingStringList((ConfigurationSection)i["intake"])) : new StorageList();
                    m.OutputList = i.ContainsKey("output") ? Settings.Storage.FindByIds(SettingStringList((ConfigurationSection)i["output"])) : new StorageList();

                    if (Settings.Filters != null && Settings.Filters.Items.Count > 0)
                    {
                        m.Include = i.ContainsKey("include") ? Settings.Filters.FindByIds(SettingStringList((ConfigurationSection)i["include"]), FilterList.FilterType.Include) : new FilterList(FilterList.FilterType.Include);
                        m.Exclude = i.ContainsKey("exclude") ? Settings.Filters.FindByIds(SettingStringList((ConfigurationSection)i["exclude"]), FilterList.FilterType.Exclude) : new FilterList(FilterList.FilterType.Exclude);
                        m.FolderInclude = i.ContainsKey("folder_include") ? Settings.Filters.FindByIds(SettingStringList((ConfigurationSection)i["folder_include"]), FilterList.FilterType.FolderInclude) : new FilterList(FilterList.FilterType.FolderInclude);
                        m.FolderExclude = i.ContainsKey("folder_exclude") ? Settings.Filters.FindByIds(SettingStringList((ConfigurationSection)i["folder_exclude"]), FilterList.FilterType.FolderExclude) : new FilterList(FilterList.FilterType.FolderExclude);
                    }

                    m.IgnorePath = TryGet(i, "ignore_path") != null ? Utilities.GetBoolValue(Utilities.GetStringValue(TryGetValue(i, "ignore_path"))) : false;
                    m.Recursive = TryGet(i, "recursive") != null ? Utilities.GetBoolValue(Utilities.GetStringValue(TryGetValue(i, "recursive"))) : true;
                    m.Mirror = TryGet(i, "mirror") != null ? Utilities.GetBoolValue(Utilities.GetStringValue(TryGetValue(i, "mirror"))) : false;
                    m.IgnoreCase = TryGet(i, "ignore_case") != null ? Utilities.GetBoolValue(Utilities.GetStringValue(TryGetValue(i, "ignore_case"))) : true;
                    m.EnableOutputManifest = TryGet(i, "enable_output_manifest") != null ? Utilities.GetBoolValue(Utilities.GetStringValue(TryGetValue(i, "enable_output_manifest"))) : true;
                    m.PurgeExpiredFiles = TryGet(i, "purge_expired_files") != null ? Utilities.GetBoolValue(Utilities.GetStringValue(TryGetValue(i, "purge_expired_files"))) : false;
                    m.MaxAge = TryGet(i, "max_age") != null ? Utilities.GetIntValue(Utilities.GetStringValue(TryGetValue(i, "max_age"))) : int.MaxValue;
                    m.ContentDisposition = Utilities.GetStringValue(TryGetValue(i, "content_disposition")).ToLower() == "attachment" ? ContentDisposition.Attachment : ContentDisposition.Inline;

                    //Transform case
                    switch (TryGet(i, "transform_case") != null ? Utilities.GetStringValue(TryGetValue(i, "transform_case")).ToUpper() : null)
                    {
                        case "UPPER":
                            m.TransformCase = AlphaCase.Upper;
                            m.IgnoreCase = true;
                            break;
                        case "LOWER":
                            m.TransformCase = AlphaCase.Lower;
                            m.IgnoreCase = true;
                            break;
                        default:
                            m.TransformCase = AlphaCase.Undefined;
                            break;
                    }

                    //Map mode
                    switch (TryGet(i, "mode") != null ? Utilities.GetStringValue(TryGetValue(i, "mode")).ToUpper() : null)
                    {
                        case "MOVE":
                            m.Mode = MapMode.Move;
                            break;
                        case "COPY":
                            m.Mode = MapMode.Copy;
                            break;
                        case "DELETE":
                            m.Mode = MapMode.Delete;
                            break;
                        default:
                            m.Mode = MapMode.Copy;
                            break;
                    }

                    //Detect if default filter enabled
                    if (m.Include.Items.Count > 0
                        || m.Exclude.Items.Count > 0
                        || m.FolderInclude.Items.Count > 0
                        || m.FolderExclude.Items.Count > 0)
                    {
                        m.FilterEnabled = true;
                    }
                    else
                    {
                        m.FilterEnabled = false;
                    }

                    //Detect if output filter enabled
                    if (m.Include.Items.Count > 0)
                    {
                        foreach (Filter filter in m.Include.Items.Values)
                        {
                            if (filter.OutputFilter.RegExString != null && filter.OutputFilter.RegExString != "")
                            {
                                m.OutputFilterEnabled = true;
                                break;
                            }
                        }
                    }

                    //Validate storage lists
                    if ((m.MapType == MapType.File || m.MapType == MapType.Repo) && (m.IntakeList.Items.Count == 0 || m.OutputList.Items.Count == 0))
                    {
                        throw new Exception("[ERROR] File and Repo maps must include at least one enabled intake storage unit and at least one output storage unit. NOTE: All storage units must be defined with lower case letters only.");
                    }
                    else if (m.MapType == MapType.Inventory && (m.IntakeList.Items.Count == 0))
                    {
                        throw new Exception("[ERROR] Inventory maps must include at least one enabled intake storage unit and at least one output storage unit.  NOTE: All storage units must be defined with lower case letters only.");
                    }

                    //Add to list
                    AllItems.Add(m);
                }
                catch (Exception ex)
                {
                    throw new Exception("[ERROR] Configuration error in map section. " + ex.Message, ex);
                }
            }
        }

        //-----------------------------------------------------------------------------
        public List<Map> FindByDirection(MapDirection Direction)
        {
            List<Map> result = new List<Map>();

            foreach (Map m in AllItems)
            {
                if (m.Enabled == false) continue;

                if (Direction == MapDirection.Download && m.IntakeList.FindByService(ServiceType.Ebstore).Items.Count > 0)
                {
                    result.Add(m);
                }
                else if (Direction == MapDirection.Upload && m.OutputList.FindByService(ServiceType.Ebstore).Items.Count > 0)
                {
                    result.Add(m);
                }
                else if (Direction == MapDirection.FileSync && (m.Mode == MapMode.Copy || m.Mode == MapMode.Move))
                {
                    result.Add(m);
                }
                else if (Direction == MapDirection.Delete && (m.Mode == MapMode.Delete))
                {
                    result.Add(m);
                }
            }

            return result;
        }

        //-----------------------------------------------------------------------------
        public List<Map> FindByMode(MapMode[] ModeList)
        {
            List<Map> result = new List<Map>();

            foreach (Map m in AllItems)
            {
                if (m.Enabled == false) continue;

                if (ModeList.ToList().Contains(m.Mode))
                {
                    result.Add(m);
                }
            }

            return result;
        }

        //-----------------------------------------------------------------------------
        private List<string> SettingStringList(ConfigurationSection Section)
        {
            List<string> list = new List<string>();

            try
            {
                var children = Section.GetChildren();
                foreach (ConfigurationSection child in children)
                {
                    list.Add(child.Value);
                }
                return list;
            }
            catch
            {
                return list;
            }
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

        //-----------------------------------------------------------------------------
        private string TryGetValue(Dictionary<string, object> Dict, string Key)
        {
            try
            {
                if (Dict.ContainsKey(Key))
                {
                    return ((ConfigurationSection)Dict[Key]).Value;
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
    public class Map
    {
        public Map(MapType MapType)
        {
            this.MapType = MapType;
        }

        public StorageList IntakeList = new StorageList();
        public StorageList OutputList = new StorageList();

        public FilterList Include = new FilterList(FilterList.FilterType.Include);
        public FilterList Exclude = new FilterList(FilterList.FilterType.Exclude);
        public FilterList FolderInclude = new FilterList(FilterList.FilterType.FolderInclude);
        public FilterList FolderExclude = new FilterList(FilterList.FilterType.FolderExclude);

        public bool FilterEnabled { get; set; }
        public bool OutputFilterEnabled { get; set; }

        public MapMode Mode { get; set; }
        public bool Enabled { get; set; }
        public bool IgnorePath { get; set; }
        public bool Recursive { get; set; }
        public bool IgnoreCase { get; set; }
        public bool Mirror { get; set; }
        public bool Attachement { get; set; }
        public int MaxAge { get; set; }
        public MapType MapType { get; set; }
        public AlphaCase TransformCase { get; set; }
        public bool PurgeExpiredFiles { get; set; }
        public bool EnableOutputManifest { get; set; }
        public ContentDisposition ContentDisposition { get; set; }
    }


    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public enum ContentDisposition
    {
        Inline, Attachment
    }

    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public enum MapMode
    {
        Move, Copy, Delete
    }


    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public enum MapType
    {
        File, Inventory, Repo
    }

    //-----------------------------------------------------------------------------
    //-----------------------------------------------------------------------------
    public class SyncItem
    {
        public ObjectFileBase IntakeFile { get; set; }
        public ObjectFileBase OutputFile { get; set; }
        public MapMode Mode { get; set; }

    }
}

