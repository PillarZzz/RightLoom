using System;
using System.Collections.Generic;
using System.Linq;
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
        internal string PackageName;
        internal bool Packaged;
        internal VendorInfo Server;
        internal VendorInfo Implementation;

        internal string VendorName
        {
            get
            {
                VendorInfo source = Implementation ?? Server;
                if (source.Microsoft)
                    return "Microsoft";
                if (!String.IsNullOrWhiteSpace(source.Company))
                    return source.Company;
                if (!String.IsNullOrWhiteSpace(source.Product))
                    return source.Product;
                if (!String.IsNullOrWhiteSpace(PackageName) && PackageName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
                    return "Microsoft";
                if (!String.IsNullOrWhiteSpace(FriendlyName))
                    return FriendlyName;
                return String.IsNullOrWhiteSpace(PackageName) ? "来源未确认" : PackageName.Split('_')[0];
            }
        }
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
                string classIndex = @"Classes\PackagedCom\ClassIndex\" + id;
                string package = null;
                foreach (bool machine in new[] { false, true })
                {
                    var data = registry.Gateway.Read(machine, classIndex, "PackageFullName") ??
                        registry.Gateway.Read(machine, classIndex, "");
                    package = data == null ? null : data.Scalar;
                    if (String.IsNullOrWhiteSpace(package))
                        package = registry.Gateway.SubKeys(machine, classIndex).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                    if (!String.IsNullOrWhiteSpace(package))
                        break;
                }
                registration = new ComRegistration
                {
                    Id = id,
                    FriendlyName = NativeMethods.ResolveTitle(registry.Text(path, "") ?? registry.Text(classIndex, "DisplayName")),
                    PackageName = package,
                    Packaged = registry.Gateway.KeyExists(false, classIndex) || registry.Gateway.KeyExists(true, classIndex),
                    Server = vendors.Identify(registry.Text(path + @"\InprocServer32", ""))
                };
                // A managed extension can share Microsoft's CLR loader with
                // every other managed extension. Its assembly owns the verbs.
                if (String.Equals(WindowsRegistryGateway.RegistryLeaf(registration.Server.Path.Replace('/', '\\')), "mscoree.dll", StringComparison.OrdinalIgnoreCase))
                {
                    Uri codeBase;
                    if (Uri.TryCreate(registry.Text(path + @"\InprocServer32", "CodeBase"), UriKind.Absolute, out codeBase) &&
                        codeBase.IsFile && !codeBase.IsUnc)
                        registration.Implementation = vendors.Identify(codeBase.LocalPath);
                }
                cache.Add(id, registration);
            }
            return registration;
        }
    }
}
