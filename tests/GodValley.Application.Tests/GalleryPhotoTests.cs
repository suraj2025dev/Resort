using GodValley.Application.Features.Cms;

namespace GodValley.Application.Tests;

public class GalleryPhotoTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    [Fact]
    public async Task Editing_a_caption_keeps_the_place_of_a_photo_and_whether_it_is_shown()
    {
        await resort.Do((CmsService s) => s.AddGalleryImageAsync("/uploads/gallery/a.jpg", null, "Pool"));
        var photo = (await resort.Do((CmsService s) => s.ListGalleryAsync(false))).Last();
        await resort.Do((CmsService s) => s.UpdateGalleryImageAsync(photo.Id, null, "Pool", photo.DisplayOrder, false));

        await resort.Do((CmsService s) => s.DescribeGalleryImageAsync(photo.Id, "  Evening at the pool ", "Night"));

        var saved = (await resort.Do((CmsService s) => s.ListGalleryAsync(false))).Single(g => g.Id == photo.Id);
        Assert.Equal(("Evening at the pool", "Night", photo.DisplayOrder, false), (saved.Caption, saved.Category, saved.DisplayOrder, saved.IsActive));

        await resort.Do((CmsService s) => s.DescribeGalleryImageAsync(photo.Id, " ", "Night"));
        Assert.Null((await resort.Do((CmsService s) => s.ListGalleryAsync(false))).Single(g => g.Id == photo.Id).Caption);
    }
}
