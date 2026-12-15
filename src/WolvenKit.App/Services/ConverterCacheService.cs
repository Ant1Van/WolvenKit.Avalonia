using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Splat;
using WolvenKit.Core.Interfaces;
using WolvenKit.RED4.Types;
using WolvenKit.App.ViewModels.Shell;

namespace WolvenKit.App.Services
{
    public interface IConverterCacheService
    {
        void InvalidateConverterCache(RedBaseClass redData);
    }

    public class ConverterCacheService : IConverterCacheService
    {
        private static ILoggerService? s_loggerService;
        private static ILoggerService? LoggerService => s_loggerService ??= Locator.Current.GetService<ILoggerService>();

        public void InvalidateConverterCache(RedBaseClass redData)
        {
            try
            {
                var app = Application.Current;
                if (app?.TryFindResource("RedTypeToChunkViewModelCollectionConverter", out var converter) == true && converter is not null)
                {
                    var converterType = converter.GetType();
                    var cacheField = converterType.GetField("s_globalCache", BindingFlags.Static | BindingFlags.NonPublic);

                    if (cacheField?.GetValue(null) is ConditionalWeakTable<RedBaseClass, List<ChunkViewModel>> cache)
                    {
                        cache.Remove(redData);
                    }
                }
            }
            catch (Exception ex)
            {
                LoggerService?.Error($"Error invalidating converter cache: {ex.Message}");
            }
        }
    }
}
