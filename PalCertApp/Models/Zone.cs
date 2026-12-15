using System;
using System.Collections.Generic;

namespace PostalCode.Models;

public partial class Zone
{
    public int Id { get; set; }

    public int? Zone1 { get; set; }

    public string? MunicipalityId { get; set; }
}
