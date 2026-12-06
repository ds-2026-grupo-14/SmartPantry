using System;

namespace SmartPantry.Pantry;

public class PantryWarningDto
{
    public Guid Id { get; set; }
    public string WarningType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime CreationTime { get; set; }
}
