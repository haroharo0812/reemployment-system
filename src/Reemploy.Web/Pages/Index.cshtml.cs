using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Reemploy.Core.Domain;
using Reemploy.Core.Services;
using Reemploy.Web.Infrastructure;

namespace Reemploy.Web.Pages;

public class IndexModel : AppPageModel
{
    public List<AcceptancePost> Posts { get; set; } = [];
    public PolicySettings Policy { get; set; } = PolicySettings.Defaults();

    public async Task<IActionResult> OnGetAsync()
    {
        if (User.Identity?.IsAuthenticated == true && !User.IsInRole("Applicant"))
            return Redirect(User.IsInRole("Dept") ? "/Dept" : "/Hr");
        Policy = await PolicySettings.LoadAsync(Db);
        Posts = await Db.Posts.AsNoTracking().Include(p => p.Department).Include(p => p.Location)
            .Where(p => p.IsOpen).OrderBy(p => p.DepartmentId).ToListAsync();
        return Page();
    }
}

public class ErrorModel : AppPageModel
{
    [BindProperty(SupportsGet = true)] public int? Code { get; set; }
    public void OnGet() { }
}
