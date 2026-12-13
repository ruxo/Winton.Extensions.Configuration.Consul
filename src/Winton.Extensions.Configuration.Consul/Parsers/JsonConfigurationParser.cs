// Copyright (c) Winton. All rights reserved.
// Licensed under the Apache License, Version 2.0. See LICENSE in the project root for license information.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Winton.Extensions.Configuration.Consul.Extensions;

namespace Winton.Extensions.Configuration.Consul.Parsers
{
  /// <inheritdoc />
  /// <summary>
  ///     Implementation of <see cref="IConfigurationParser" /> for parsing JSON Configuration.
  /// </summary>
  public sealed class JsonConfigurationParser : IConfigurationParser
  {
    /// <inheritdoc />
    public IDictionary<string, string?> Parse(Stream stream)
    {
      return new ConfigurationBuilder()
        .AddJsonArrayStream(stream)
        .Build()
        .AsEnumerable()
        // AsEnumerable also yields every section (e.g. "parent" for "parent:child") with a null value; keep leaf values only.
        // A JSON null leaf is stored as an empty string, so it is not dropped here.
        .Where(pair => pair.Value is not null)
        .ToDictionary(pair => pair.Key, pair => pair.Value);
    }
  }
}