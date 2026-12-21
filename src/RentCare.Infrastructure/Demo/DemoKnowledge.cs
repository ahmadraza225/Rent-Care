namespace RentCare.Infrastructure.Demo;

/// <summary>
/// Text of the demo knowledge-base documents (written for RentCare, fictional policies).
/// In production this text is extracted from uploaded PDFs, chunked and embedded by the backend (see AHMED_BACKEND_HANDOFF.md §I).
/// Paragraphs are separated by blank lines; each paragraph becomes one retrievable chunk.
/// </summary>
public static class DemoKnowledge
{
    public const string Handbook = """
        Section 1 – Reporting a repair. Report every repair through the RentCare app under Maintenance, then Report an issue. Choose the category that best fits, describe what you can see, when it started and whether it is getting worse, and attach up to six photos. You will receive a reference number such as RC-1042 straight away.

        Section 2 – Choosing a priority. Use Emergency only when there is a risk to safety or serious damage to the building: no heating or hot water in winter, a major leak that cannot be contained, exposed or sparking wiring, a gas smell, or a door that cannot be locked. Use High for problems that make part of the home unusable, Medium for faults that are inconvenient, and Low for cosmetic issues.

        Section 3 – Response times. Our target times from when you report are: Emergency – attend within 4 hours; High – within 24 hours; Medium – within 3 working days; Low – within 7 working days. You can follow every step on the request timeline in the app.

        Section 4 – Tenant responsibilities. Tenants are responsible for replacing light bulbs, batteries in remote controls, smoke-alarm test checks, clearing hair from plug holes, keeping extractor fans clean, and minor damage caused by misuse. Lost remotes and keys are replaced at the tenant's cost.

        Section 5 – Access for repairs. Add access instructions when you report a problem, for example where a key is kept or whether there are pets. If you give permission to enter, the technician may let themselves in during the agreed slot. Technicians always carry RentCare identification.

        Section 6 – After the repair. The technician uploads before and after photos and a summary. The property manager reviews and approves the work, and you receive a notification when the request is closed. If the problem returns, tell us from the request screen and we will reopen it.
        """;

    public const string Emergency = """
        Emergency repairs policy. An emergency is any issue that puts people at risk or could cause serious damage to the building if not handled within hours. Report emergencies in the app with priority Emergency; the on-call manager is alerted immediately.

        Gas. If you smell gas, do not use switches or flames. Open windows, turn off the gas at the meter if safe, leave the property and call the National Gas Emergency number on 0800 111 999. Then report it in the app.

        Water leaks. Turn off the water at the stopcock, usually under the kitchen sink, and switch off electrics near the leak. Contain water with towels or a bucket and report the leak as Emergency if it cannot be contained, or High if it is a slow drip.

        Electrical faults. If a socket sparks, smells of burning or a light fitting is exposed, switch off the circuit at the consumer unit and do not use it. Report as Emergency. Never attempt electrical repairs yourself.

        Security. If an external door or ground-floor window cannot be locked, report it as Emergency so it can be secured the same day.
        """;

    public const string Heating = """
        Heating and hot water guide. Most apartments use a combination boiler that heats water on demand. The normal boiler pressure is between 1.0 and 1.5 bar when cold. If the pressure is below 0.5 bar the boiler will lock out.

        Topping up pressure. Locate the filling loop under the boiler, open both valves slowly until the gauge reads 1.2 bar, then close them. If pressure keeps dropping every few days, report it as a High priority heating request because there may be a leak.

        Cold radiators. If a radiator is cold at the top and warm at the bottom it needs bleeding. Turn the heating off, use a radiator key on the bleed valve until water appears, then close it and check the boiler pressure. If a radiator is completely cold, check the valve is open before reporting.

        Fault codes. Note any code shown on the boiler display, such as F28 (ignition failure) or F22 (low pressure), and include it in your request description. Do not remove the boiler cover.

        Thermostats and timers. Resetting the time on the programmer after a power cut or clock change usually fixes heating that comes on at the wrong time. Instructions are on the inside of the programmer cover.
        """;

    public const string Pests = """
        Pest control procedure. Report signs of mice, rats, cockroaches, bed bugs or wasp nests with category Pest control and include photos of droppings or damage where possible. Treatment is arranged by the property manager with an approved contractor at no cost to the tenant, unless the infestation was caused by the tenant.

        Before a treatment visit, clear the cupboards under the sink and around the kitchen units, store food in sealed containers and keep pets away from treated areas for 24 hours. Most treatments need a follow-up visit after 10 to 14 days.

        Prevention. Keep food sealed, empty bins regularly, and report gaps around pipes or damaged air bricks so they can be sealed.
        """;

    public const string Damp = """
        Damp and mould guidance. Condensation mould usually appears as black spots on cold surfaces such as window reveals, bathroom ceilings and behind furniture on external walls. Wipe it with a mould-removal spray, keep extractor fans running during and after showers and cooking, and dry clothes outside or in a ventilated room.

        When to report. Report mould that returns within a week of cleaning, damp patches that feel wet, peeling plaster or a musty smell, with category Structural damage. Include photos and say which wall or room is affected. The manager will arrange an inspection to check for leaks or failed seals.

        Keep a small gap between furniture and external walls, and leave trickle vents on windows open.
        """;

    public const string Contractor = """
        Contractor site safety standards. Workers must accept or decline each job in the RentCare app within 2 hours of assignment for emergencies and within 1 working day for other jobs. Call the tenant before arrival when the request includes a phone number.

        On arrival, show RentCare identification, take before photos, and post a progress update when work starts. Isolate water, gas or electricity before working on a system and restore it before leaving.

        Completion. Upload after photos, write a short summary of the work carried out and parts used, record actual hours, and leave the area clean. The property manager approves the work before the job is closed. Reopened jobs are prioritised for the same worker unless reassigned.
        """;
}
