using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.ComponentModel.Composition.Hosting;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Blish_HUD.Content;
using Gw2Sharp.WebApi.V2.Models;

namespace Blish_HUD.Modules {

    public class ModuleManager : IDisposable {

        private static readonly Logger Logger = Logger.GetLogger<ModuleManager>();

        private static readonly List<string> _dirtyNamespaces = new List<string>();

        public event EventHandler<EventArgs> ModuleEnabled;
        public event EventHandler<EventArgs> ModuleDisabled;

        public event EventHandler<EventArgs> ModuleLoaded;

        public void OnModuleLoaded(object _, EventArgs e) {
            this.ModuleLoaded?.Invoke(this, e);
        }

        private Assembly _moduleAssembly;
        
        private bool _forceAllowDependency = false;

        /// <summary>
        /// Indicates that the modules assembly has been loaded into memory.
        /// </summary>
        public bool AssemblyLoaded => _moduleAssembly != null;
        
        /// <summary>
        /// Used to indicate if a different version of the assembly has previously
        /// been loaded preventing us from loading another of a different version.
        /// </summary>
        public bool IsModuleAssemblyStateDirty { get; private set; }
        
        /// <summary>
        /// Indicates if the module is currently enabled.
        /// </summary>
        public bool Enabled { get; private set; }

        /// <summary>
        /// Indicates if the module has finished loading.
        /// </summary>
        public bool Loaded => this.ModuleInstance?.RunState == ModuleRunState.Loaded;

        public bool DependenciesMet =>
            State.IgnoreDependencies
         || Manifest.Dependencies.TrueForAll(d => d.GetDependencyDetails().CheckResult == ModuleDependencyCheckResult.Available);

        /// <summary>
        /// Indicates if all required module dependencies are enabled and have
        /// finished loading.
        /// </summary>
        public bool DependenciesLoaded {
            get {
                if (State.IgnoreDependencies) return true;

                foreach (var dependency in Manifest.Dependencies) {
                    var details = dependency.GetDependencyDetails();

                    if (details.CheckResult != ModuleDependencyCheckResult.Available) {
                        return false;
                    }

                    if (!dependency.IsBlishHud && details.Module?.Loaded != true) {
                        return false;
                    }
                }

                return true;
            }
        }

        public Manifest Manifest { get; }

        public ModuleState State { get; }

        public IDataReader DataReader { get; }

        [Import]
        public Module ModuleInstance { get; private set; }

        internal ModuleManager(Manifest manifest, ModuleState state, IDataReader dataReader) {
            this.Manifest   = manifest;
            this.State      = state;
            this.DataReader = dataReader;

            if (_dirtyNamespaces.Contains(this.Manifest.Namespace)) {
                this.IsModuleAssemblyStateDirty = true;
            }

            AppDomain.CurrentDomain.AssemblyResolve += CurrentDomainOnAssemblyResolve;
        }

        public bool TryEnable() {
            return TryEnable(false);
        }

        /// <summary>
        /// Attempts to enable the module.
        /// </summary>
        /// <param name="userInitiated">
        /// Indicates that the user explicitly requested the module to be enabled. When <see langword="true"/>,
        /// missing required API permissions are approved as part of the user's consent.
        /// </param>
        public bool TryEnable(bool userInitiated) {
            if (this.Enabled                                             // We're already enabled.
             || this.IsModuleAssemblyStateDirty                          // User updated the module after the old assembly had already been enabled.
             || GameService.Module.ModuleIsExplicitlyIncompatible(this)) // Module is on the explicit "incompatibile" list.
                return false;

            if (!this.DependenciesMet) {
                Logger.Warn("Module {module} cannot be enabled because its dependencies are not currently available.", this.Manifest.GetDetailedName());
                return false;
            }

            if (!this.DependenciesLoaded) {
                Logger.Debug("Module {module} cannot be enabled until its dependencies have finished loading.", this.Manifest.GetDetailedName());
                return false;
            }

            var missingPermissions = this.GetMissingRequiredApiPermissions();

            if (userInitiated) {
                if (this.State.UserEnabledPermissions == null) {
                    // Nothing has been saved yet, so default all requested permissions on.
                    this.State.UserEnabledPermissions = this.Manifest.ApiPermissions.Keys.ToArray();
                    GameService.Settings.Save();
                } else if (missingPermissions.Length > 0) {
                    // An explicit enable request from the user is consent for any required permissions.
                    this.State.UserEnabledPermissions = this.State.UserEnabledPermissions.Concat(missingPermissions)
                                                                                          .Distinct()
                                                                                          .ToArray();
                    GameService.Settings.Save();
                }
            } else if (missingPermissions.Length > 0) {
                Logger.Warn("Module {module} requires approval for API permission(s): {permissions}.",
                            this.Manifest.GetDetailedName(),
                            string.Join(", ", missingPermissions));

                return false;
            }

            var moduleParams = ModuleParameters.BuildFromManifest(this.Manifest, this);

            if (moduleParams != null) {
                string packagePath = this.Manifest.Package.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                                         ? this.Manifest.Package
                                         : $"{this.Manifest.Package}.dll";

                if (this.DataReader.FileExists(packagePath)) {
                    ComposeModuleFromFileSystemReader(packagePath, moduleParams);

                    if (this.ModuleInstance != null) {
                        if (!_dirtyNamespaces.Contains(this.Manifest.Namespace)) {
                            _dirtyNamespaces.Add(this.Manifest.Namespace);
                        }

                        this.ModuleInstance.ModuleLoaded += OnModuleLoaded;

                        this.Enabled = true;

                        try {
                            this.ModuleInstance.DoInitialize();
                            this.ModuleInstance.DoLoad();

                            this.ModuleEnabled?.Invoke(this, EventArgs.Empty);
                        } catch (TypeLoadException ex) {
                            this.ModuleInstance = null;
                            this.Enabled        = false;
                            Logger.Error(ex, "Module {module} failed to load because it depended on a type which is not available in this version.  Ensure you are using the correct module and Blish HUD versions.", this.Manifest.GetDetailedName());
                        }
                    }
                } else {
                    Logger.Error($"Assembly '{packagePath}' could not be loaded from {this.DataReader.GetType().Name}.");
                }
            }

            this.State.Enabled = this.Enabled;
            GameService.Settings.Save();

            GameService.Module.SortMenuItems();

            return this.Enabled;
        }

        internal TokenPermission[] GetMissingRequiredApiPermissions() {
            var approvedPermissions = this.State.UserEnabledPermissions ?? Array.Empty<TokenPermission>();

            return this.Manifest.ApiPermissions
                       .Where(pair => !pair.Value.Optional && !approvedPermissions.Contains(pair.Key))
                       .Select(pair => pair.Key)
                       .ToArray();
        }

        public void Disable() {
            Disable(new HashSet<ModuleManager>());
        }

        private void Disable(HashSet<ModuleManager> disabling) {
            if (!disabling.Add(this)) return;

            GameService.Module.CancelModuleEnable(this);

            // Disable any modules which depend on this module before disabling
            // this module so that dependents are always unloaded first.
            foreach (var dependentModule in GameService.Module.GetModulesRequiring(this)) {
                dependentModule.Disable(disabling);
            }

            if (!this.Enabled) {
                if (this.State.Enabled) {
                    this.State.Enabled = false;
                    GameService.Settings.Save();
                }

                return;
            }

            this.Enabled = false;

            if (this.ModuleInstance != null) {
                this.ModuleInstance.ModuleLoaded -= OnModuleLoaded;
            }

            try {
                this.ModuleInstance?.Dispose();
            } catch (Exception ex) {
                Logger.GetLogger(this.ModuleInstance != null ? this.ModuleInstance.GetType() : typeof(ModuleManager)).Error(ex, "Module {module} threw an exception while unloading.", this.Manifest.GetDetailedName());
                
                if (ApplicationSettings.Instance.DebugEnabled) {
                    // To assist in debugging modules
                    throw;
                }
            }

            this.ModuleInstance = null;
            
            this.ModuleDisabled?.Invoke(this, EventArgs.Empty);

            this.State.Enabled = this.Enabled;
            GameService.Settings.Save();

            GameService.Module.SortMenuItems();
        }

        public void DeleteModule() {
            Disable();
            GameService.Module.UnregisterModule(this);
            this.DataReader.DeleteRoot();
        }

        private Assembly LoadPackagedAssembly(string assemblyPath) {
            string symbolsPath = assemblyPath.Replace(".dll", ".pdb");

            byte[] assemblyData = this.DataReader.GetFileBytes(assemblyPath);
            byte[] symbolData   = this.DataReader.GetFileBytes(symbolsPath) ?? new byte[0];

            return Assembly.Load(assemblyData, symbolData);
        }

        private Assembly GetResourceAssembly(Assembly requestingAssembly, AssemblyName resourceDetails, string assemblyPath) {
            // Avoid loading resource assembly from wrong module
            if (_moduleAssembly != requestingAssembly) return null;

            // English is default — ignore it
            if (!string.Equals(resourceDetails.CultureInfo.TwoLetterISOLanguageName, "en")) {
                // Non-English resource to be loaded
                assemblyPath = $"{resourceDetails.CultureName}/{assemblyPath}";

                if (this.DataReader.FileExists(assemblyPath)) {
                    try {
                        return LoadPackagedAssembly(assemblyPath);
                    } catch (Exception ex) {
                        Logger.Debug(ex, "Failed to load resource {dependency} for {module}.", resourceDetails.FullName, this.Manifest.GetDetailedName());
                    }
                } else {
                    Logger.Debug("Resource assembly {dependency} for {module} could not be found.", resourceDetails.FullName, this.Manifest.GetDetailedName());
                }
            }

            return null;
        }

        private Assembly CurrentDomainOnAssemblyResolve(object sender, ResolveEventArgs args) {
            if (this.Enabled || _forceAllowDependency) {
                var assemblyDetails = new AssemblyName(args.Name);

                string assemblyPath = $"{assemblyDetails.Name}.dll";

                if (!Equals(assemblyDetails.CultureInfo, CultureInfo.InvariantCulture)) {
                    return GetResourceAssembly(args.RequestingAssembly, assemblyDetails, assemblyPath);
                }

                if (!this.DataReader.FileExists(assemblyPath)) return null;

                Logger.Debug("Requested dependency {dependency} ({assemblyName}) was found by module {module}.", args.Name, assemblyPath, this.Manifest.GetDetailedName());

                try {
                    return LoadPackagedAssembly(assemblyPath);
                } catch (Exception ex) {
                    Logger.Warn(ex, "Failed to load dependency {dependency} for {module}.", args.Name, this.Manifest.GetDetailedName());
                }
            }

            return null;
        }

        private void ComposeModuleFromFileSystemReader(string dllName, ModuleParameters parameters) {
            if (_moduleAssembly == null) {
                try {
                    if (!this.DataReader.FileExists(dllName)) {
                        Logger.Warn("Module {module} does not contain assembly DLL {dll}", this.Manifest.GetDetailedName(), dllName);
                        return;
                    }

                    _moduleAssembly = LoadPackagedAssembly(dllName);

                    if (_moduleAssembly == null) {
                        Logger.Warn("Module {module} failed to load assembly DLL {dll}.", this.Manifest.GetDetailedName(), dllName);
                        return;
                    }
                } catch (ReflectionTypeLoadException ex) {
                    Logger.Warn(ex, "Module {module} failed to load due to a type exception. Ensure that you are using the correct version of the Module", this.Manifest.GetDetailedName());
                    return;
                } catch (BadImageFormatException ex) {
                    Logger.Warn(ex, "Module {module} failed to load.  Check that it is a compiled module.", this.Manifest.GetDetailedName());
                    return;
                } catch (Exception ex) {
                    Logger.Warn(ex, "Module {module} failed to load due to an unexpected error.", this.Manifest.GetDetailedName());
                    return;
                }
            }

            var catalog   = new AssemblyCatalog(_moduleAssembly);
            var container = new CompositionContainer(catalog);

            container.ComposeExportedValue("ModuleParameters", parameters);

            _forceAllowDependency = true;

            try {
                container.SatisfyImportsOnce(this);
            } catch (CompositionException ex) {
                Logger.Warn(ex, "Module {module} failed to be composed.", this.Manifest.GetDetailedName());
            } catch (FileNotFoundException ex) {
                Logger.Warn(ex, "Module {module} failed to load a dependency.", this.Manifest.GetDetailedName());
            } catch (ReflectionTypeLoadException ex) {
                Logger.Warn(ex, "Module {module} failed to load because it depended on something not available in this version.  Ensure you are using the correct module and Blish HUD versions.", this.Manifest.GetDetailedName());
            }

            _forceAllowDependency = false;
        }

        public void Dispose() {
            Disable();

            GameService.Module.UnregisterModule(this);

            this.ModuleEnabled = null;
            this.ModuleDisabled = null;

            this.ModuleLoaded = null;

            _moduleAssembly = null;

            this.DataReader?.Dispose();
        }

    }

}
