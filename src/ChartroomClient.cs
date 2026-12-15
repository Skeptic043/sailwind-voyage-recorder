using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace VoyageRecorder
{
    /// <summary>
    /// Talks to Chartroom Voyages' static GitHub Pages data and GitHub's Device Flow / Issues API using Unity's
    /// native <see cref="UnityWebRequest"/> coroutines (zero Mono <c>HttpWebRequest</c> threads or lingering
    /// sockets, so Sailwind always exits cleanly).
    /// </summary>
    internal sealed class ChartroomClient
    {
        // Public GitHub App Client ID for Device Flow (scoped only to Issues on sailwind-chartroom-voyages;
        // no client secret is used or shipped).
        public const string DefaultGitHubClientId = "Iv23lisbZY6MGnd2m4j6";

        private const string UserAgent = "Sailwind-VoyageRecorder/" + Plugin.Version;

        internal sealed class DeviceCodeInfo
        {
            public string DeviceCode;
            public string UserCode;
            public string VerificationUri;
            public int IntervalSeconds;
            public int ExpiresInSeconds;
        }

        internal sealed class SubmitResult
        {
            public bool Ok;
            public string IssueUrl;
            public string Error;
        }

        private readonly Dictionary<string, ChartroomCatalog.CourseBoard> boardCache =
            new Dictionary<string, ChartroomCatalog.CourseBoard>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ChartroomCatalog.WorldDetail> worldCache =
            new Dictionary<string, ChartroomCatalog.WorldDetail>(StringComparer.OrdinalIgnoreCase);

        public List<ChartroomCatalog.SiteWorld> Worlds { get; private set; }
        public List<ChartroomCatalog.SiteCourseSummary> Courses { get; private set; }
        public string SignedInUser { get; private set; }
        public bool IsSignedIn => !string.IsNullOrEmpty(accessToken);

        private string accessToken;
        private readonly string tokenPath;
        private UnityWebRequest activeRequest;

        public void AbortPending()
        {
            var req = activeRequest;
            activeRequest = null;
            if (req != null)
            {
                try { req.Abort(); } catch { }
            }
        }

        public ChartroomClient()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            tokenPath = Path.Combine(string.IsNullOrEmpty(appData) ? "." : appData, "VoyageRecorder", "github.dat");
            LoadSavedToken();
        }

        public bool IsWorldPublished(string worldKey)
        {
            if (string.IsNullOrEmpty(worldKey) || Worlds == null) return worldKey == "vanilla";
            foreach (var w in Worlds)
                if (string.Equals(w.Key, worldKey, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public IEnumerator FetchCatalog(bool forceRefresh, Action<List<ChartroomCatalog.SiteWorld>, List<ChartroomCatalog.SiteCourseSummary>, string> done)
        {
            if (!forceRefresh && Worlds != null && Courses != null)
            {
                done(Worlds, Courses, null);
                yield break;
            }

            string worldsErr = null, worldsJson = null;
            yield return HttpGet(VoyageExport.SiteBaseUrl + "data/worlds.json", null, (text, err) => { worldsJson = text; worldsErr = err; });
            if (worldsErr != null) { done(null, null, worldsErr); yield break; }

            string coursesErr = null, coursesJson = null;
            yield return HttpGet(VoyageExport.SiteBaseUrl + "data/courses.json", null, (text, err) => { coursesJson = text; coursesErr = err; });
            if (coursesErr != null) { done(null, null, coursesErr); yield break; }

            try
            {
                Worlds = ChartroomCatalog.ParseWorlds(worldsJson);
                Courses = ChartroomCatalog.ParseCourses(coursesJson);
                done(Worlds, Courses, null);
            }
            catch (Exception ex) { done(null, null, ex.Message); }
        }

        public IEnumerator FetchCourseBoard(string courseId, bool forceRefresh, Action<ChartroomCatalog.CourseBoard, string> done)
        {
            if (!forceRefresh && boardCache.TryGetValue(courseId, out var cached))
            {
                done(cached, null);
                yield break;
            }
            string url = VoyageExport.SiteBaseUrl + "data/boards/" + Uri.EscapeDataString(courseId) + ".json";
            string raw = null, err = null;
            yield return HttpGet(url, null, (t, e) => { raw = t; err = e; });
            if (err != null) { done(null, err); yield break; }
            try
            {
                var parsed = ChartroomCatalog.ParseCourseBoard(raw);
                if (parsed != null) boardCache[courseId] = parsed;
                done(parsed, null);
            }
            catch (Exception ex) { done(null, ex.Message); }
        }

        public IEnumerator FetchWorldDetail(string worldKey, bool forceRefresh, Action<ChartroomCatalog.WorldDetail, string> done)
        {
            if (!forceRefresh && worldCache.TryGetValue(worldKey, out var cached))
            {
                done(cached, null);
                yield break;
            }
            string url = VoyageExport.SiteBaseUrl + "data/worlds/" + Uri.EscapeDataString(worldKey) + ".json";
            string raw = null, err = null;
            yield return HttpGet(url, null, (t, e) => { raw = t; err = e; });
            if (err != null) { done(null, err); yield break; }
            try
            {
                var parsed = ChartroomCatalog.ParseWorldDetail(raw);
                if (parsed != null) worldCache[worldKey] = parsed;
                done(parsed, null);
            }
            catch (Exception ex) { done(null, ex.Message); }
        }

        public IEnumerator DeviceLoginFlow(string clientId, Action<DeviceCodeInfo> onCode, Action<string, string> onFinished)
        {
            if (string.IsNullOrWhiteSpace(clientId))
            {
                onFinished(null, "No GitHub OAuth Client ID is configured.");
                yield break;
            }

            // GitHub Apps derive permissions from the App's own fine-grained settings (Issues: write on one repo),
            // never classic OAuth scopes like public_repo.
            string payload = SimpleJson.Stringify(new Dictionary<string, object>
            {
                ["client_id"] = clientId.Trim()
            });

            string raw = null, err = null;
            yield return HttpPostJson("https://github.com/login/device/code", payload, null, (t, e, _) => { raw = t; err = e; });
            if (err != null) { onFinished(null, err); yield break; }

            DeviceCodeInfo info;
            try
            {
                var obj = SimpleJson.ParseObject(raw);
                string deviceCode = obj?.Str("device_code");
                string userCode = obj?.Str("user_code");
                string verifyUri = SafeGitHubVerifyUri(obj?.Str("verification_uri"));
                if (string.IsNullOrEmpty(deviceCode) || string.IsNullOrEmpty(userCode))
                {
                    onFinished(null, obj?.Str("error_description") ?? "GitHub did not return a device code.");
                    yield break;
                }
                info = new DeviceCodeInfo
                {
                    DeviceCode = deviceCode,
                    UserCode = userCode,
                    VerificationUri = verifyUri,
                    IntervalSeconds = Math.Max(5, obj.Int("interval") ?? 5),
                    ExpiresInSeconds = Math.Max(60, obj.Int("expires_in") ?? 900)
                };
            }
            catch (Exception ex) { onFinished(null, ex.Message); yield break; }

            onCode(info);

            float deadline = Time.realtimeSinceStartup + info.ExpiresInSeconds;
            int waitSeconds = info.IntervalSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForSecondsRealtime(waitSeconds);
                string pollPayload = SimpleJson.Stringify(new Dictionary<string, object>
                {
                    ["client_id"] = clientId.Trim(),
                    ["device_code"] = info.DeviceCode,
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
                });
                string pollRaw = null, pollErr = null;
                yield return HttpPostJson("https://github.com/login/oauth/access_token", pollPayload, null, (t, e, _) => { pollRaw = t; pollErr = e; });
                if (pollErr != null) { onFinished(null, pollErr); yield break; }

                var obj = SafeParse(pollRaw);
                string token = obj?.Str("access_token");
                if (!string.IsNullOrEmpty(token))
                {
                    string userRaw = null, userErr = null;
                    yield return HttpGet("https://api.github.com/user", token, (t, e) => { userRaw = t; userErr = e; });
                    string login = SafeParse(userRaw)?.Str("login", "GitHub user") ?? "GitHub user";
                    accessToken = token;
                    SignedInUser = login;
                    SaveToken(token, login);
                    onFinished(login, null);
                    yield break;
                }

                string error = obj?.Str("error", "");
                if (error == "authorization_pending") continue;
                if (error == "slow_down") { waitSeconds += 5; continue; }
                onFinished(null, error == "expired_token" || error == "access_denied"
                    ? "GitHub sign-in was cancelled or expired."
                    : (obj?.Str("error_description") ?? "GitHub sign-in failed."));
                yield break;
            }
            onFinished(null, "GitHub sign-in timed out.");
        }

        public void SignOut()
        {
            accessToken = null;
            SignedInUser = null;
            try { if (File.Exists(tokenPath)) File.Delete(tokenPath); }
            catch { /* ignore cleanup failure */ }
        }

        public IEnumerator SubmitIssue(string title, string body, Action<SubmitResult> done)
        {
            if (string.IsNullOrEmpty(accessToken))
            {
                done(new SubmitResult { Ok = false, Error = "Not signed in to GitHub." });
                yield break;
            }
            if (body.Length > 65000)
            {
                done(new SubmitResult { Ok = false, Error = "Voyage is too large for an inline GitHub issue; use the browser form instead." });
                yield break;
            }
            string url = "https://api.github.com/repos/" + VoyageExport.RepoOwner + "/" + VoyageExport.RepoName + "/issues";
            // Labels are omitted here because GitHub ignores them for non-collaborators; the workflow reads the
            // top-line "Submission: <kind>" header in the body and applies the label itself.
            string payload = SimpleJson.Stringify(new Dictionary<string, object>
            {
                ["title"] = title,
                ["body"] = body
            });
            string raw = null, err = null;
            long statusCode = 0;
            yield return HttpPostJson(url, payload, accessToken, (t, e, code) => { raw = t; err = e; statusCode = code; });
            if (statusCode == 401)
            {
                SignOut();
                done(new SubmitResult { Ok = false, Error = "GitHub sign-in expired or was revoked. Please sign in again." });
                yield break;
            }
            if (err != null) { done(new SubmitResult { Ok = false, Error = err }); yield break; }
            var obj = SafeParse(raw);
            string htmlUrl = obj?.Str("html_url");
            if (string.IsNullOrEmpty(htmlUrl))
                done(new SubmitResult { Ok = false, Error = obj?.Str("message") ?? "GitHub did not accept the submission." });
            else
                done(new SubmitResult { Ok = true, IssueUrl = htmlUrl });
        }

        private static string SafeGitHubVerifyUri(string uri)
        {
            const string fallback = "https://github.com/login/device";
            if (string.IsNullOrWhiteSpace(uri)) return fallback;
            return uri.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) ? uri.Trim() : fallback;
        }

        private IEnumerator HttpGet(string url, string bearerToken, Action<string, string> done)
        {
            using (var req = UnityWebRequest.Get(url))
            {
                activeRequest = req;
                req.timeout = 15;
                req.SetRequestHeader("User-Agent", UserAgent);
                req.SetRequestHeader("Accept", "application/json");
                if (!string.IsNullOrEmpty(bearerToken))
                    req.SetRequestHeader("Authorization", "Bearer " + bearerToken);
                yield return req.SendWebRequest();
                if (activeRequest == req) activeRequest = null;
                if (req.isNetworkError || req.isHttpError)
                {
                    string body = req.downloadHandler?.text;
                    string msg = SafeParse(body)?.Str("message") ?? req.error ?? ("HTTP " + req.responseCode);
                    done(null, msg);
                }
                else
                {
                    done(req.downloadHandler?.text ?? "", null);
                }
            }
        }

        private IEnumerator HttpPostJson(string url, string jsonBody, string bearerToken, Action<string, string, long> done)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                activeRequest = req;
                req.uploadHandler = new UploadHandlerRaw(bytes);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = 20;
                req.SetRequestHeader("User-Agent", UserAgent);
                req.SetRequestHeader("Accept", "application/json");
                req.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                if (!string.IsNullOrEmpty(bearerToken))
                    req.SetRequestHeader("Authorization", "Bearer " + bearerToken);
                yield return req.SendWebRequest();
                if (activeRequest == req) activeRequest = null;
                if (req.isNetworkError || req.isHttpError)
                {
                    string body = req.downloadHandler?.text;
                    string msg = SafeParse(body)?.Str("message") ?? req.error ?? ("HTTP " + req.responseCode);
                    done(null, msg, req.responseCode);
                }
                else
                {
                    done(req.downloadHandler?.text ?? "", null, req.responseCode);
                }
            }
        }

        private static Dictionary<string, object> SafeParse(string text)
        {
            try { return SimpleJson.ParseObject(text); }
            catch { return null; }
        }

        // Local token persistence using Windows DPAPI (crypt32.dll) so the token is bound to the current Windows user.
        private void SaveToken(string token, string login)
        {
            try
            {
                string dir = Path.GetDirectoryName(tokenPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string payload = SimpleJson.Stringify(new Dictionary<string, object> { ["token"] = token, ["login"] = login ?? "" });
                File.WriteAllBytes(tokenPath, ProtectBytes(Encoding.UTF8.GetBytes(payload)));
            }
            catch { /* keep token in memory for this session */ }
        }

        private void LoadSavedToken()
        {
            try
            {
                if (!File.Exists(tokenPath)) return;
                byte[] plain = UnprotectBytes(File.ReadAllBytes(tokenPath));
                if (plain == null) return;
                var obj = SimpleJson.ParseObject(Encoding.UTF8.GetString(plain));
                accessToken = obj?.Str("token");
                SignedInUser = obj?.Str("login");
            }
            catch { accessToken = null; SignedInUser = null; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref DataBlob pDataIn, string szDataDescr, IntPtr pOptionalEntropy,
            IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy,
            IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);

        private static byte[] ProtectBytes(byte[] plain)
        {
            var input = new DataBlob { cbData = plain.Length, pbData = Marshal.AllocHGlobal(plain.Length) };
            var output = new DataBlob();
            try
            {
                Marshal.Copy(plain, 0, input.pbData, plain.Length);
                if (!CryptProtectData(ref input, "VoyageRecorder", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out output))
                    throw new InvalidOperationException("DPAPI protect failed.");
                byte[] result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally
            {
                if (input.pbData != IntPtr.Zero) Marshal.FreeHGlobal(input.pbData);
                if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
            }
        }

        private static byte[] UnprotectBytes(byte[] encrypted)
        {
            var input = new DataBlob { cbData = encrypted.Length, pbData = Marshal.AllocHGlobal(encrypted.Length) };
            var output = new DataBlob();
            try
            {
                Marshal.Copy(encrypted, 0, input.pbData, encrypted.Length);
                if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out output))
                    return null;
                byte[] result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally
            {
                if (input.pbData != IntPtr.Zero) Marshal.FreeHGlobal(input.pbData);
                if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
            }
        }
    }
}
