using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using WolvenKit.Common.Services;
using WolvenKit.Core.Extensions;
using WolvenKit.RED4.Types;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

namespace WolvenKit.App.Models;

public interface IBrowsableType
{
    public string GetBrowsableName();
    public string? GetBrowsableValue();
    public string? GetBrowsableType();
}

public interface IBrowsableDictionary
{
    public IEnumerable<string> GetPropertyNames();
    public object? GetPropertyValue(string name);
}

public interface ITweakXLItem : IRedType
{
    public TweakDBID ID { get; set; }
}
