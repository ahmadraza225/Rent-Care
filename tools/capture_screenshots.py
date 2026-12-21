"""
Captures REAL screenshots of the running RentCare apps with Playwright (Chromium).

Prerequisites (from the repo root):
    dotnet run --project src/RentCare.Web --launch-profile http             # http://localhost:5200
    dotnet run --project src/RentCare.Mobile.Preview --launch-profile http  # http://localhost:5210
    pip install playwright && python -m playwright install chromium
Run:
    python tools/capture_screenshots.py

Web screens are captured at 1440x900. Mobile screens are the shared mobile Razor UI rendered by the
browser preview host at 390x844 (iPhone-size, 2x) — the same components the .NET MAUI app hosts.
All data shown is the fictional in-memory demo dataset.
"""
import sys
from pathlib import Path
from playwright.sync_api import sync_playwright, Page

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "RentCare_Documentation" / "Screenshots"
WEB = "http://localhost:5200"
MOB = "http://localhost:5210"
PASSWORD = "Demo@123"
shots: list[str] = []


def save(page: Page, folder: str, name: str, full_page: bool = False, settle: int = 700):
    page.wait_for_timeout(settle)
    path = OUT / folder / f"{name}.png"
    path.parent.mkdir(parents=True, exist_ok=True)
    if full_page:  # sticky bars would be stitched into the middle of a full-page capture
        page.add_style_tag(content=".m-appbar,.m-tabbar,.m-actionbar,.topbar,.toast-host{position:static!important;transform:none!important}.toast-host{display:none!important}")
        page.wait_for_timeout(200)
    page.screenshot(path=str(path), full_page=full_page)
    shots.append(str(path.relative_to(ROOT)))
    print("saved", path.relative_to(ROOT))


def wait_text(page: Page, text: str, timeout: int = 20000):
    page.get_by_text(text, exact=False).first.wait_for(timeout=timeout)


def web(p):
    browser = p.chromium.launch()
    ctx = browser.new_context(viewport={"width": 1440, "height": 900}, device_scale_factor=1)
    page = ctx.new_page()
    page.goto(f"{WEB}/login")
    wait_text(page, "Sign in to the manager dashboard")
    save(page, "Web", "01-login")

    page.fill("#email", "sarah.mitchell@rentcare.demo")
    page.fill("#password", PASSWORD)
    page.get_by_role("button", name="Sign in", exact=True).click()
    wait_text(page, "Portfolio overview")
    wait_text(page, "Recent maintenance requests")
    save(page, "Web", "02-dashboard", settle=1200)
    save(page, "Web", "02b-dashboard-full", full_page=True)

    def go(path, text, name, full=False):
        page.goto(f"{WEB}/{path}")
        wait_text(page, text)
        save(page, "Web", name, full_page=full, settle=1100)

    go("maintenance", "Showing", "03-maintenance-requests")
    page.get_by_role("tab", name="Needs assignment").click()
    page.wait_for_timeout(900)
    save(page, "Web", "03b-maintenance-filtered")

    page.goto(f"{WEB}/maintenance")
    wait_text(page, "Showing")
    page.get_by_text("Leaking pipe under bathroom sink").first.click()
    wait_text(page, "Issue details")
    save(page, "Web", "04-request-details-submitted", settle=1000)
    page.get_by_role("button", name="Assign worker").click()
    wait_text(page, "Estimated hours")
    page.get_by_role("textbox", name="Instructions for the worker").fill("Check the compression fitting under the basin; key is with the concierge.")
    save(page, "Web", "05-assign-worker-dialog", settle=900)
    page.locator(".modal-footer .btn-primary").click()
    wait_text(page, "Awaiting acceptance")
    save(page, "Web", "06-request-assigned", full_page=True, settle=1000)

    # A completed job awaiting approval (before/after photos)
    page.goto(f"{WEB}/maintenance?status=Completed")
    wait_text(page, "Showing")
    page.locator("tbody tr").first.click()
    wait_text(page, "Ready for your review")
    save(page, "Web", "07-request-awaiting-approval", full_page=True, settle=1000)
    page.get_by_role("button", name="Approve work").click()
    wait_text(page, "Approve completed work?")
    save(page, "Web", "07b-approve-dialog")
    page.get_by_role("button", name="Approve & close").click()
    page.wait_for_timeout(1200)
    save(page, "Web", "07c-request-approved")

    go("work-orders", "Work orders", "08-work-orders")
    go("schedule", "Week of", "09-worker-schedule")
    go("workers", "Maintenance workers", "10-workers")
    page.get_by_text("James Carter").first.click()
    wait_text(page, "Current jobs")
    save(page, "Web", "11-worker-details", full_page=True, settle=1000)
    page.goto(f"{WEB}/workers")
    wait_text(page, "Maintenance workers")
    page.get_by_role("button", name="Add worker").click()
    wait_text(page, "Max concurrent jobs")
    page.locator(".modal-footer .btn-primary").click()
    page.wait_for_timeout(500)
    save(page, "Web", "12-add-worker-validation")

    go("properties", "Your portfolio", "13-properties")
    page.get_by_text("Harbour View Residences").first.click()
    wait_text(page, "Units")
    save(page, "Web", "14-property-details", settle=1200)
    go("units", "All apartments", "15-units")
    go("tenants", "Residents", "16-tenants")
    page.locator("tbody tr").first.click()
    wait_text(page, "Maintenance history")
    save(page, "Web", "16b-tenant-details", settle=900)

    go("announcements", "Property announcements", "17-announcements")
    page.get_by_role("button", name="New announcement").click()
    wait_text(page, "Audience")
    save(page, "Web", "17b-new-announcement")
    go("documents", "AI knowledge source", "18-documents")
    go("reports", "Reports & analytics", "19-reports", full=True)
    page.goto(f"{WEB}/assistant")
    wait_text(page, "AI maintenance assistant")
    page.get_by_placeholder("Ask about repairs").fill("What is the response time for a high priority repair?")
    page.keyboard.press("Enter")
    wait_text(page, "approved documents say", 15000)
    save(page, "Web", "20-ai-assistant", settle=800)
    go("notifications", "Updates about requests", "21-notifications")
    go("profile", "Personal details", "22-profile")
    go("settings", "Integration status", "23-settings")

    # Responsive check: dashboard on a tablet-width viewport
    page.set_viewport_size({"width": 820, "height": 1100})
    go("", "Portfolio overview", "24-dashboard-tablet")
    browser.close()


def mobile(p):
    browser = p.chromium.launch()
    def new_page():
        ctx = browser.new_context(viewport={"width": 390, "height": 844}, device_scale_factor=2, is_mobile=True, has_touch=True)
        return ctx.new_page()

    # ---------- Tenant ----------
    page = new_page()
    page.goto(f"{MOB}/login")
    wait_text(page, "Welcome to RentCare")
    save(page, "Mobile", "01-login")
    page.goto(f"{MOB}/register")
    wait_text(page, "Create your account")
    page.get_by_role("button", name="Create account").click()
    page.wait_for_timeout(500)
    save(page, "Mobile", "02-register-validation")
    page.goto(f"{MOB}/forgot-password")
    wait_text(page, "Reset password")
    save(page, "Mobile", "03-forgot-password")

    page.goto(f"{MOB}/login")
    wait_text(page, "Welcome to RentCare")
    page.fill("#m-email", "emma.clarke@rentcare.demo")
    page.fill("#m-pass", PASSWORD)
    page.get_by_role("button", name="Sign in", exact=True).click()
    wait_text(page, "Report an issue")
    wait_text(page, "Active requests")
    save(page, "Mobile", "04-tenant-dashboard", settle=1000)

    def go(path, text, name, full=False):
        page.goto(f"{MOB}/{path}")
        wait_text(page, text)
        save(page, "Mobile", name, full_page=full, settle=1000)

    go("tenant/home", "Your unit", "05-my-property")
    go("tenant/requests", "Maintenance requests", "06-tenant-requests")

    page.goto(f"{MOB}/tenant/requests/new")
    wait_text(page, "What's the problem?")
    page.fill("#c-title", "Leaking pipe under bathroom sink")
    page.fill("#c-desc", "Water is dripping from the pipe joint under the basin. The cabinet floor is wet and starting to swell.")
    page.get_by_role("button", name="Suggest category & priority").click()
    wait_text(page, "Suggested")
    save(page, "Mobile", "07-create-request", settle=700)
    save(page, "Mobile", "07b-create-request-full", full_page=True)
    page.get_by_role("button", name="Submit request").click()
    wait_text(page, "Repair progress")
    save(page, "Mobile", "08-request-submitted", settle=1500)

    page.get_by_text("Full timeline").click()
    wait_text(page, "Full history")
    save(page, "Mobile", "09-repair-tracking-timeline", full_page=True)

    # A request that is in progress (with technician)
    page.goto(f"{MOB}/tenant/requests")
    wait_text(page, "Maintenance requests")
    page.get_by_text("Kitchen extractor fan not working").first.click()
    wait_text(page, "Your technician")
    save(page, "Mobile", "10-request-details-in-progress", full_page=True)

    go("notifications", "Notifications", "11-tenant-notifications")
    go("tenant/announcements", "Announcements", "12-announcements")
    go("tenant/documents", "Documents", "13-documents")
    page.goto(f"{MOB}/assistant")
    wait_text(page, "Maintenance assistant")
    page.get_by_role("button", name="My radiator is cold at the top").click()
    wait_text(page, "approved documents say", 15000)
    save(page, "Mobile", "14-ai-assistant", settle=800)
    go("more", "Profile & settings", "15-more-menu")
    go("profile", "Personal details", "16-profile-settings", full=True)

    # ---------- Worker ----------
    page = new_page()
    page.goto(f"{MOB}/login")
    wait_text(page, "Welcome to RentCare")
    page.fill("#m-email", "james.carter@rentcare.demo")
    page.fill("#m-pass", PASSWORD)
    page.get_by_role("button", name="Sign in", exact=True).click()
    wait_text(page, "Today's schedule")
    save(page, "Mobile", "20-worker-dashboard", settle=1000)
    save(page, "Mobile", "20b-worker-dashboard-full", full_page=True)

    go("worker/jobs", "Assigned jobs", "21-assigned-jobs")
    page.get_by_text("No hot water in the flat").first.click()
    wait_text(page, "New assignment")
    save(page, "Mobile", "22-job-details-pending", settle=900)
    page.get_by_role("button", name="Accept job").click()
    wait_text(page, "Start work")
    save(page, "Mobile", "23-job-accepted", settle=900)
    page.get_by_role("button", name="Change").first.click()
    wait_text(page, "Schedule visit")
    save(page, "Mobile", "24-schedule-visit")
    page.get_by_role("button", name="Cancel").last.click()
    page.get_by_role("button", name="Start work").click()
    wait_text(page, "Mark job completed")
    page.get_by_role("button", name="Before photos").click()
    wait_text(page, "Upload before photos")
    save(page, "Mobile", "25-upload-photos")
    page.get_by_role("button", name="Cancel").last.click()
    page.fill("input[aria-label='Repair note']", "Boiler showed F28. Gas supply valve was half closed after meter work — reopened and relit.")
    page.get_by_role("button", name="Add note").click()
    wait_text(page, "Note added")
    save(page, "Mobile", "26-job-in-progress", full_page=True, settle=900)
    page.get_by_role("button", name="Mark job completed").click()
    wait_text(page, "Complete job")
    save(page, "Mobile", "27-complete-job-dialog")
    page.get_by_role("button", name="Cancel").last.click()

    page.goto(f"{MOB}/worker/jobs")
    wait_text(page, "Assigned jobs")
    page.get_by_role("button", name="Active", exact=False).click()
    page.get_by_text("Blocked shower drain").first.click()
    wait_text(page, "Before & after photos")
    save(page, "Mobile", "28-job-before-photo", full_page=True)

    go("worker/schedule", "My schedule", "29-worker-schedule")
    go("worker/history", "Job history", "30-job-history")
    go("notifications", "Notifications", "31-worker-notifications")
    browser.close()


if __name__ == "__main__":
    which = sys.argv[1] if len(sys.argv) > 1 else "all"
    with sync_playwright() as p:
        if which in ("all", "web"): web(p)
        if which in ("all", "mobile"): mobile(p)
    print(f"{len(shots)} screenshots captured")
