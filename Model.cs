using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace RightLoom
{
    // JSON numbers cannot faithfully round-trip all 64-bit integers. Store scalar
    // numbers as invariant strings and byte arrays as base64, alongside their kind.
    internal sealed class RegistryData
    {
        public RegistryValueKind Kind
        {
            get; set;
        }
        public string Scalar
        {
            get; set;
        }
        public string[] Strings
        {
            get; set;
        }

        internal static RegistryData From(RegistryValueKind kind, object data)
        {
            RegistryData value = new RegistryData { Kind = kind };
            switch (kind)
            {
                case RegistryValueKind.MultiString:
                    value.Strings = (string[])((string[])data).Clone();
                    break;
                case RegistryValueKind.Binary:
                case RegistryValueKind.None:
                    value.Scalar = Convert.ToBase64String((byte[])data);
                    break;
                case RegistryValueKind.DWord:
                case RegistryValueKind.QWord:
                    value.Scalar = Convert.ToString(data, CultureInfo.InvariantCulture);
                    break;
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString:
                    value.Scalar = (string)data;
                    break;
                default:
                    throw new InvalidDataException("Unsupported registry value type.");
            }
            return value;
        }

        internal object Decode()
        {
            switch (Kind)
            {
                case RegistryValueKind.MultiString:
                    return Strings;
                case RegistryValueKind.Binary:
                case RegistryValueKind.None:
                    return Convert.FromBase64String(Scalar);
                case RegistryValueKind.DWord:
                    return Int32.Parse(Scalar, CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord:
                    return Int64.Parse(Scalar, CultureInfo.InvariantCulture);
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString:
                    return Scalar;
                default:
                    throw new InvalidDataException("Unsupported registry value type.");
            }
        }

        internal static bool Equal(RegistryData a, RegistryData b)
        {
            if (a == null || b == null)
                return a == b;
            return a.Kind == b.Kind && a.Scalar == b.Scalar &&
                System.Collections.StructuralComparisons.StructuralEqualityComparer.Equals(a.Strings, b.Strings);
        }
    }

    internal sealed class RegistryOp
    {
        public string Path
        {
            get; set;
        }
        public string Name
        {
            get; set;
        }
        public RegistryData NewData
        {
            get; set;
        }
        public bool KeyExisted
        {
            get; set;
        }
        public bool ValueExisted
        {
            get; set;
        }
        public RegistryValueKind OriginalKind
        {
            get; set;
        }
        public RegistryData OriginalRawData
        {
            get; set;
        }
        public RegistryData UndoData
        {
            get; set;
        }
        public List<string> CleanupKeys
        {
            get; set;
        }
        public List<string> CreatedKeys
        {
            get; set;
        }

        internal static RegistryOp Change(string path, string name, RegistryData data)
        {
            return new RegistryOp { Path = path, Name = name, NewData = data };
        }

        internal static RegistryOp Set(string path, string name, object data, RegistryValueKind kind)
        {
            return Change(path, name, RegistryData.From(kind, data));
        }
    }

    internal sealed class ActionBackup
    {
        public string Id { get; set; }
        public ActionDefinition Prior { get; set; }
    }

    internal sealed class Transaction
    {
        public List<ActionBackup> ActionsBefore { get; set; }
        public string Category { get; set; }
        public bool CatalogWasAbsent { get; set; }
        public string ActionId { get; set; }
        public ActionDefinition PriorAction { get; set; }
        public string TransactionId
        {
            get; set;
        }
        public string TimestampUtc
        {
            get; set;
        }
        public string Summary
        {
            get; set;
        }
        public int Remaining
        {
            get; set;
        }
        public string State
        {
            get; set;
        }
        public List<RegistryOp> RegistryOps
        {
            get; set;
        }
    }
}
