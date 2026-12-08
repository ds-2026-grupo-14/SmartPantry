using System;

namespace SmartPantry.Books;

public class BookExcelDto
{
    public string Name { get; set; } = string.Empty;

    public string AuthorName { get; set; } = string.Empty;

    public BookType Type { get; set; }

    public DateTime PublishDate { get; set; }

    public float Price { get; set; }
}
