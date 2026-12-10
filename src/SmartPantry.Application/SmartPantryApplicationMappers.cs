using Riok.Mapperly.Abstractions;
using Volo.Abp.Mapperly;
using SmartPantry.Authors;
using SmartPantry.Books;
using SmartPantry.Products;

namespace SmartPantry;

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public partial class SmartPantryBookToBookDtoMapper : MapperBase<Book, BookDto>
{
    [MapperIgnoreTarget(nameof(BookDto.AuthorName))]
    public override partial BookDto Map(Book source);

    [MapperIgnoreTarget(nameof(BookDto.AuthorName))]
    public override partial void Map(Book source, BookDto destination);
}

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public partial class SmartPantryCreateUpdateBookDtoToBookMapper : MapperBase<CreateUpdateBookDto, Book>
{
    [MapperIgnoreTarget(nameof(Book.Id))]
    [MapperIgnoreTarget(nameof(Book.ExtraProperties))]
    [MapperIgnoreTarget(nameof(Book.ConcurrencyStamp))]
    [MapperIgnoreTarget(nameof(Book.CreationTime))]
    [MapperIgnoreTarget(nameof(Book.CreatorId))]
    [MapperIgnoreTarget(nameof(Book.LastModificationTime))]
    [MapperIgnoreTarget(nameof(Book.LastModifierId))]
    public override partial Book Map(CreateUpdateBookDto source);

    [MapperIgnoreTarget(nameof(Book.Id))]
    [MapperIgnoreTarget(nameof(Book.ExtraProperties))]
    [MapperIgnoreTarget(nameof(Book.ConcurrencyStamp))]
    [MapperIgnoreTarget(nameof(Book.CreationTime))]
    [MapperIgnoreTarget(nameof(Book.CreatorId))]
    [MapperIgnoreTarget(nameof(Book.LastModificationTime))]
    [MapperIgnoreTarget(nameof(Book.LastModifierId))]
    public override partial void Map(CreateUpdateBookDto source, Book destination);
}

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public partial class SmartPantryAuthorToAuthorDtoMapper : MapperBase<Author, AuthorDto>
{
    public override partial AuthorDto Map(Author source);

    public override partial void Map(Author source, AuthorDto destination);
}

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public partial class SmartPantryCreateUpdateAuthorDtoToAuthorMapper : MapperBase<CreateUpdateAuthorDto, Author>
{
    [MapperIgnoreTarget(nameof(Author.Id))]
    [MapperIgnoreTarget(nameof(Author.ExtraProperties))]
    [MapperIgnoreTarget(nameof(Author.ConcurrencyStamp))]
    [MapperIgnoreTarget(nameof(Author.CreationTime))]
    [MapperIgnoreTarget(nameof(Author.CreatorId))]
    [MapperIgnoreTarget(nameof(Author.LastModificationTime))]
    [MapperIgnoreTarget(nameof(Author.LastModifierId))]
    [MapperIgnoreTarget(nameof(Author.IsDeleted))]
    [MapperIgnoreTarget(nameof(Author.DeleterId))]
    [MapperIgnoreTarget(nameof(Author.DeletionTime))]
    public override partial Author Map(CreateUpdateAuthorDto source);

    [MapperIgnoreTarget(nameof(Author.Id))]
    [MapperIgnoreTarget(nameof(Author.ExtraProperties))]
    [MapperIgnoreTarget(nameof(Author.ConcurrencyStamp))]
    [MapperIgnoreTarget(nameof(Author.CreationTime))]
    [MapperIgnoreTarget(nameof(Author.CreatorId))]
    [MapperIgnoreTarget(nameof(Author.LastModificationTime))]
    [MapperIgnoreTarget(nameof(Author.LastModifierId))]
    [MapperIgnoreTarget(nameof(Author.IsDeleted))]
    [MapperIgnoreTarget(nameof(Author.DeleterId))]
    [MapperIgnoreTarget(nameof(Author.DeletionTime))]
    public override partial void Map(CreateUpdateAuthorDto source, Author destination);
}

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public partial class SmartPantryAuthorToAuthorExcelDtoMapper : MapperBase<Author, AuthorExcelDto>
{
    public override partial AuthorExcelDto Map(Author source);

    public override partial void Map(Author source, AuthorExcelDto destination);
}

[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public partial class SmartPantryProductToProductDtoMapper : MapperBase<Product, ProductDto>
{
    public override partial ProductDto Map(Product source);

    public override partial void Map(Product source, ProductDto destination);
}
