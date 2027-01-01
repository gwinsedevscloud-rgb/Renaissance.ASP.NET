"""Rehearses a release: starts the live version on an empty SQL Server, adds old records, then starts the new version twice."""
import json, os, subprocess, sys, time, urllib.error, urllib.request

LIVE, NEW = sys.argv[1:3]
SA = os.environ["SA"]
DB = f"Server=localhost,1433;Database=RenaissanceDb;User Id=sa;Password={SA};TrustServerCertificate=True;MultipleActiveResultSets=True"
MED = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"
failed = []


def sql(text, db="RenaissanceDb"):
    done = subprocess.run(["docker", "exec", "-i", "sql", "/opt/mssql-tools18/bin/sqlcmd", "-S", "localhost", "-U", "sa", "-P", SA, "-C", "-b",
                           "-I", "-d", db, "-h", "-1", "-W", "-s", "|", "-Q", "SET NOCOUNT ON; " + text], capture_output=True, text=True)
    if done.returncode:
        raise RuntimeError(done.stdout + done.stderr)
    return done.stdout.strip()


def check(name, got, want=True):
    ok = got == want
    print("ok  " if ok else "FAIL", name, "" if ok else f"got {got!r}, wanted {want!r}", flush=True)
    failed.extend([] if ok else [name])


def call(path, body=None, token=None, method=None, extra=None):
    headers = {**(extra or {}), "Content-Type": "application/json", "Host": "medreach.ecews.org", **({"Authorization": "Bearer " + token} if token else {})}
    request = urllib.request.Request("http://127.0.0.1:5290/api/" + path, json.dumps(body).encode() if body is not None else None, headers, method=method)
    try:
        with urllib.request.urlopen(request, timeout=60) as reply:
            text = reply.read().decode()
            return reply.status, json.loads(text) if text else None
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode()[:300]


def start(folder, **settings):
    env = {**os.environ, "ConnectionStrings__DefaultConnection": DB, "RENAISSANCE_JWT_KEY": "rehearsal-only-" + "k" * 40,
           "ASPNETCORE_URLS": "http://127.0.0.1:5290", **settings}
    log = open("api.log", "w+")
    process = subprocess.Popen(["dotnet", "Renaissance.Api.dll"], cwd=folder, env=env, stdout=log, stderr=subprocess.STDOUT)
    for _ in range(150):
        time.sleep(1)
        if process.poll() is not None:
            break
        try:
            urllib.request.urlopen(urllib.request.Request("http://127.0.0.1:5290/api/auth/me", headers={"Host": "medreach.ecews.org"}), timeout=5)
        except urllib.error.HTTPError:
            return process
        except OSError:
            continue
    log.seek(0)
    print(log.read()[-6000:])
    sys.exit("The API did not start.")


def stop(process):
    process.terminate()
    process.wait(30)
    text = open("api.log").read()
    print("\n".join(line for line in text.splitlines() if "Archived " in line and "sample" in line or "not replaced" in line or "xception:" in line)[:3000])


for _ in range(60):
    try:
        sql("SELECT 1", "master")
        break
    except RuntimeError:
        time.sleep(2)

stop(start(LIVE, ASPNETCORE_ENVIRONMENT="Development", SampleData__Enabled="true"))
upgrading = sql("SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId LIKE '%AddStaffEmail'") == "0"
print("Upgrading from a version without staff email:", upgrading)
names = iter(range(99))


def copy(table, where, changes):
    x = f"#x{next(names)}"
    return f"SELECT TOP 1 * INTO {x} FROM {table} WHERE {where}; UPDATE {x} SET {changes}; INSERT INTO {table} SELECT * FROM {x}; "


sql(copy("tenant", f"Id='{MED}'", "Id='bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb', Code='acme', Name='Acme'")
    + copy("patient", "Archived=0", "Id='cccccccc-cccc-cccc-cccc-cccccccccccc', TenantId='bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb', ClientNumber='ACME-1', CreatedBy='staff'")
    + copy("ren_triage", "Archived=0", "Id=NEWID(), PatientId='cccccccc-cccc-cccc-cccc-cccccccccccc'")
    + copy("care_program", f"TenantId='{MED}'", "Id='dddddddd-dddd-dddd-dddd-dddddddddddd', Name='Running HIM', OutreachCode='HIMX', ProgramType='Primary', LinkedClinicalModule=NULL, Status='Active'")
    + copy("patient", f"Archived=0 AND TenantId='{MED}'", "Id=NEWID(), ClientNumber='HIMX-0001', CreatedBy='nurse', CareProgramId='dddddddd-dddd-dddd-dddd-dddddddddddd'")
    + copy("app_user", "UserName='nurse'", "Id='eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee', UserName='meo', RoleId='a1000000-0000-0000-0000-000000000004'")
    + "INSERT INTO user_module_access (UserId, Module) VALUES ('eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee','Administration'),('eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee','Stakeholders');")
# The example patients are dated from today. Old ones are those from before 30 December 2026, so the date must not move.
sql("UPDATE patient SET CreatedDate='2026-12-01'; UPDATE secondary_outreach_registration SET CreatedDate='2026-12-01'")
old = int(sql(f"SELECT COUNT(*) FROM patient WHERE TenantId='{MED}' AND Archived=0"))
total = int(sql("SELECT COUNT(*) FROM patient"))
print("Old MedReach patients:", old)

process = start(NEW, ASPNETCORE_ENVIRONMENT="Production")
live = "SELECT COUNT(*) FROM patient WHERE TenantId='" + MED + "' AND Archived=0"
check("only new patients are left", sql(live + " AND CreatedBy<>'sample-2026-12'"), "0")
check("new patients", sql(live), "26")
check("old ones are kept, archived", sql("SELECT COUNT(*) FROM patient WHERE Archived=1 AND UpdatedBy='sample-2026-12'"), str(old))
check("nothing erased", int(sql("SELECT COUNT(*) FROM patient")), total + 26)
check("other organization untouched", sql("SELECT COUNT(*) FROM patient p JOIN ren_triage t ON t.PatientId=p.Id WHERE p.ClientNumber='ACME-1' AND p.Archived=0 AND t.Archived=0"), "1")
for table in "ren_triage consultation ren_laboratory ren_pharmacy_prescription ren_optometrist dental_consultation service_record ancillary_service ren_referral ren_ophthalmologist".split():
    check(table + " has no old record", sql(f"SELECT COUNT(*) FROM {table} r JOIN patient p ON p.Id=r.PatientId WHERE p.Archived=1 AND r.Archived=0"), "0")
check("HIM patients join the running outreach", sql("SELECT COUNT(*) FROM patient WHERE Archived=0 AND CareProgramId='dddddddd-dddd-dddd-dddd-dddddddddddd'"), "16")
check("patient numbers are unique", sql(f"SELECT COUNT(*)-COUNT(DISTINCT ClientNumber) FROM patient WHERE TenantId='{MED}'"), "0")
modules = "('Clients','Triage','Consultations','Pharmacy','Laboratory','Dental','CancerCare','Ecg')"
check("M&E role opens patient care", sql(f"SELECT COUNT(*) FROM role_module_access WHERE RoleId='a1000000-0000-0000-0000-000000000004' AND Module IN {modules}"), "8")
if upgrading:
    check("M&E officers open patient care", sql(f"SELECT COUNT(*) FROM user_module_access WHERE UserId='eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee' AND Module IN {modules}"), "8")

status, signed = call("auth/login", {"organizationCode": "medreach", "userName": "admin", "password": "Admin@123"})
check("sign in", status, 200)
status, reply = call("auth/change-password", {"currentPassword": "Admin@123", "newPassword": "River-stone-88"}, signed["token"])
print("change password:", status)
status, signed = call("auth/login", {"organizationCode": "medreach", "userName": "admin", "password": "River-stone-88"})
token = signed["token"]
status, report = call("stakeholders-dashboard/him-report", token=token)
check("HIM report", (status, report["registered"], [b["title"] for b in report["registration"]]) if status == 200 else (status, report), (200, 16, ["Gender", "Marital status"]))
status, page = call("stakeholders-dashboard/consolidated", token=token)
if status == 200:
    kpis, places = page["overview"]["kpis"], page["locations"]
    check("old dental and ancillary records exist", int(sql("SELECT (SELECT COUNT(*) FROM dental_consultation WHERE Archived=1) + (SELECT COUNT(*) FROM ancillary_service WHERE Archived=1)")) > 0)
    check("dashboard patients", (kpis["totalClients"], kpis["newClientsThisMonth"]), (26, 26))
    check("dashboard encounters are the new patients' only", (kpis["totalEncounters"], kpis["encountersThisMonth"], kpis["avgEncountersPerClient"]), (70, 70, 2.7))
    check("dashboard pharmacy", (kpis["pendingPharmacyOrders"], kpis["pharmacyDispenseRate"]), (4, 66.7))
    check("dashboard projection counts encounters only", page["overview"]["insights"]["projectedMonthlyEncounters"], 70)
    check("dashboard locations", sorted((p["patients"], p["visits"]) for p in places if p["patients"] or p["visits"]), [(10, 18), (16, 52)])
    labs = page["overview"]["labSurveillance"]
    check("dashboard positive tests", (labs["malariaPositives"], labs["hivPositives"], labs["tbPositives"], labs["totalLabTests"]), (2, 1, 0, 18))
else:
    check("dashboard", (status, page), 200)
for path in ("patients", "triage", "laboratory", "consultations", "pharmacy", "care-programs", "stakeholders-dashboard", "referrals/queue/Triage"):
    status, reply = call(path, token=token)
    check("opens " + path, status, 200)
triage = call("referrals/queue/Triage", token=token)[1]
check("waiting for triage", len(triage) if isinstance(triage, list) else triage, 5)
if isinstance(triage, list) and triage:
    check("attend", call("referrals/%s/claim" % triage[0]["id"], {}, token)[0], 200)
    counts = call("referrals/module-counts", token=token)[1]
    check("an unfinished patient still counts as waiting", next((c["pendingCount"] for c in counts if c["module"] == "Triage"), None) if isinstance(counts, list) else counts, 5)
    inbox = call("referrals/inbox", token=token)[1]
    check("an unfinished patient comes first in the bell", inbox[0]["status"] if isinstance(inbox, list) and inbox else inbox, "InProgress")
him = "dddddddd-dddd-dddd-dddd-dddddddddddd"
status, reply = call("care-programs/register-patient", {"careProgramId": him, "fullName": "Rehearsal Person", "age": 40, "ageUnit": "Years", "sex": "Female"}, token)
check("a new patient can still be registered", status in (200, 201), True) if status in (200, 201) else check("register", (status, reply), 201)
patient = sql("SELECT TOP 1 t.PatientId FROM ren_triage t JOIN patient p ON p.Id=t.PatientId WHERE t.Archived=0 AND p.Archived=0 AND p.CareProgramId='%s' AND EXISTS (SELECT 1 FROM ren_laboratory l WHERE l.PatientId=p.Id AND l.Archived=0)" % him)
status, checks = call("patients/%s/checks" % patient, token=token)
check("vitals and results beside the consultation", (status, len(checks["vitals"]) > 0, len(checks["tests"]) > 0) if status == 200 else (status, checks), (200, True, True))
status, copy = call("care-programs/%s/setup/copy" % him, {"program": {"name": "Cloned outreach", "startDate": "2027-03-01", "endDate": "2027-03-03", "targetCommunity": "Eket", "outreachCode": "CLONE1"}}, token)
check("an outreach can be cloned", (status, copy["program"]["status"], copy["program"]["registeredCount"]) if status == 200 else (status, copy), (200, "Draft", 0))
if status == 200:
    source = call("care-programs/%s/setup/copy" % him, token=token)[1]
    print("cloned:", len(copy["items"]), "items,", len(copy["labTests"]), "tests,", len(copy["program"]["staff"]), "staff, step", copy["program"]["setupStep"])
    check("the clone has the same items", [(i["name"], i["quantity"]) for i in copy["items"]], [(i["name"], i["quantity"]) for i in source["items"]])
    check("the clone has the same service points", copy["program"]["flowModules"], source["program"]["flowModules"])
outreaches = call("feedback/outreaches", token=token)[1]
check("each started outreach has a feedback form", him in [o["id"] for o in outreaches] if isinstance(outreaches, list) else outreaches)
status, link = call("feedback/" + him, token=token)
check("feedback link", (status, len(link["token"]), link["open"]) if status == 200 else (status, link), (200, 12, True))
form = "feedback-form/" + link["token"]
status, reply = call(form)
check("the form opens without signing in", status, 200)
number = sql("SELECT TOP 1 ClientNumber FROM patient WHERE Archived=0 AND CareProgramId='%s'" % him)
answers = {"heard": "Other", "heardOther": "Radio", "access": "Easy", "time": "Yes", "waiting": "Agree", "clean": "Agree", "courteous": "Agree", "satisfied": "Agree",
           "knowledge": "Yes", "problems": "No", "treated": "Not Applicable", "improve": "Agree", "action": "Yes", "again": "Definitely", "needs": "Agree",
           "recommend": "Yes", "services": "Immunization|Family planning", "overall": "Excellent", "liked": "Kind staff"}
sent = {"id": "11111111-2222-3333-4444-555555555555", "patientNumber": number, "answers": answers}
check("feedback sent, once", [call(form, sent)[1].get("result") for _ in range(2)], ["sent", "sent"])
check("feedback kept once", sql("SELECT COUNT(*) FROM feedback_response"), "1")
check("a patient number answers once", call(form, dict(sent, id="11111111-2222-3333-4444-666666666666"))[1].get("result"), "already")
status, results = call("feedback/results?careProgramId=" + him, token=token)
check("feedback indicators", [k["value"] for k in results["kpis"]] if status == 200 else (status, results), [100, 4, 100, 100, 100, 100, 100])
check("all outreaches together", call("feedback/results", token=token)[1].get("responses"), 1)
status, people = call("feedback/%s/patients?all=true&search=%s" % (him, number.lower()), token=token)
check("the patient shows as answered", [p["answered"] for p in people["patients"]] if status == 200 else (status, people), [True])
status, phones = call("feedback/%s/phones" % him, token=token)
waiting = call("feedback/" + him, token=token)[1]["toSend"]
print("phones to send to:", len(phones["phones"]), "waiting:", waiting)
check("everybody on the copied list is ticked off", call("feedback/%s/sent?asOf=%s" % (him, phones["asOf"]), {}, token), (200, waiting))
check("nobody waits for the form any more", call("feedback/%s/patients" % him, token=token)[1]["total"] <= people["total"] + 26 and call("feedback/" + him, token=token)[1]["toSend"], 0)
check("existing outreaches stay online", sql("SELECT COUNT(*) FROM care_program WHERE WorksOffline=1"), "0")
check("a tablet of an online outreach stays here", call("lan/where?code=himx"), (200, {"app": "medreach", "offline": False}))
status, reply = call("care-programs/%s/setup/connection" % him, {"worksOffline": True}, token, "PUT")
check("an outreach can be set to offline", (status, reply["program"]["worksOffline"]) if status == 200 else (status, reply), (200, True))
check("its tablets are sent to the outreach computer", call("lan/where?code=himx"), (200, {"app": "medreach", "offline": True}))
check("the online server does not act as one", call("lan/hello?code=himx")[0], 404)
status, reply = call("care-programs/register-patient", {"careProgramId": him, "fullName": "Wrong Place", "age": 40, "ageUnit": "Years", "sex": "Female"}, token)
check("its patients are not registered here", (status >= 400, "offline outreach" in str(reply)), (True, True))
status, reply = call("outreach-computers/connect", {"computerId": "computer-0123456789abcdef", "label": "Rehearsal laptop"}, token)
check("an outreach computer gets a key", (status, len(reply["key"])) if status == 200 else (status, reply), (200, 64))
if status == 200:
    computer = {"X-Computer-Id": "computer-0123456789abcdef", "X-Computer-Key": reply["key"]}
    check("the key is accepted", call("outreach-computers/check", extra=computer)[0], 204)
    check("a wrong key is not", call("outreach-computers/check", extra={**computer, "X-Computer-Key": "0" * 64})[0], 401)
    check("the key itself is not kept", sql("SELECT COUNT(*) FROM field_device WHERE ComputerKeyHash='%s'" % reply["key"]), "0")
    check("its outreaches", [o["code"] for o in call("outreach-computers/outreaches", extra=computer)[1]], ["HIMX"])
    sizes = {}
    for part in ["organization", "logo", "roles", "role-modules", "users", "user-modules", "settings", "modules", "links", "programmes",
                 "staff", "drugs", "stock", "stock-days", "patients", "cards", "tablets"]:
        status, page = call("outreach-computers/setup/%s?skip=0&outreach=himx" % part, extra=computer)
        sizes[part] = len(page["rows"]) if status == 200 else (status, page)
    print("setup:", sizes)
    check("every part of the setup can be read", all(isinstance(n, int) for n in sizes.values()) and sizes["programmes"] == 1 and sizes["users"] > 0 and sizes["patients"] > 0, True)
    sent = {"deviceId": "outreach-computer", "patients": [{"clientRecordId": "99999999-0000-0000-0000-000000000001", "careProgramId": him, "clientNumber": "HIMX-LAP0001",
            "samePatientNumber": "HIMX-LAP0001", "fullName": "Laptop Person", "age": 33, "ageUnit": "Years", "sex": "Male", "capturedAtUtc": "2026-12-30T08:00:00Z"}]}
    pushed = [call("outreach-computers/push", sent, extra=computer) for _ in range(2)]
    check("it sends without a password", [(s, r["failedCount"]) if s == 200 else (s, r) for s, r in pushed], [(200, 0), (200, 0)])
    check("saved once", sql("SELECT COUNT(*) FROM patient WHERE ClientNumber='HIMX-LAP0001'"), "1")
    check("blocked", call("field-sync/devices/computer-0123456789abcdef/block", {}, token)[0], 200)
    check("a blocked computer is refused", call("outreach-computers/push", sent, extra=computer)[0], 403)
check("the online server is no outreach computer", (call("cloud-connection/start")[1], call("cloud-connection/state")[0]), ({"new": False}, 404))
kept = sql(live)
stop(process)

stop(start(NEW, ASPNETCORE_ENVIRONMENT="Production"))
check("a restart changes nothing", sql(live), kept)
sys.exit("Failed: " + ", ".join(failed) if failed else 0)
