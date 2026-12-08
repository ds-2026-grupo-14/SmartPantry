using System;

namespace SmartPantry.Authors;

public class AuthorExcelDto
{
    public string Name { get; set; } = string.Empty;

    public DateTime BirthDate { get; set; }

    public string? ShortBio { get; set; }
}
