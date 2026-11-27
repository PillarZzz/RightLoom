using System;
using System.Collections.Generic;
using Microsoft.Win32;

namespace RightLoom
{
    internal sealed class MergedRegistry
    {
        internal readonly IRegistryGateway Gateway;

        internal MergedRegistry(IRegistryGateway registry)
        {
            Gateway = registry;
        }

        internal RegistryData Value(string path, string name)
        {
            return Gateway.Read(false, path, name) ?? Gateway.Read(true, path, name);
        }

        internal string Text(string path, string name)
        {
            RegistryData data = Value(path, name);
            return data != null && (data.Kind == RegistryValueKind.String || data.Kind == RegistryValueKind.ExpandString)
                ? data.Scalar : null;
        }
    }

    internal sealed class ComRegistration
    {
        internal string Id;
        internal string FriendlyName;
        internal VendorInfo Server;
    }

    internal sealed class ClsidResolver
    {
        private readonly MergedRegistry registry;
        private readonly VendorIdentifier vendors;
        private readonly Dictionary<string, ComRegistration> cache =
            new Dictionary<string, ComRegistration>(StringComparer.OrdinalIgnoreCase);

        internal ClsidResolver(MergedRegistry registry, VendorIdentifier vendors)
        {
            this.registry = registry;
            this.vendors = vendors;
        }

        internal ComRegistration Resolve(string value)
        {
            Guid guid;
            if (!Guid.TryParse(value, out guid))
                return new ComRegistration { Server = vendors.Identify("") };
            string id = guid.ToString("B").ToUpperInvariant();
            ComRegistration registration;
            if (!cache.TryGetValue(id, out registration))
            {
                string path = @"Classes\CLSID\" + id;
                registration = new ComRegistration
                {
                    Id = id,
                    FriendlyName = NativeMethods.ResolveTitle(registry.Text(path, "")),
                    Server = vendors.Identify(registry.Text(path + @"\InprocServer32", ""))
                };
                cache.Add(id, registration);
            }
            return registration;
        }
    }
}
