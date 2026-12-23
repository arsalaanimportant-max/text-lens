using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TextLens
{
    internal static class SelfTest
    {
        internal static int Run(string[] args)
        {
            if (args.Length != 2) return 2;
            try
            {
                Verify().GetAwaiter().GetResult();
                File.WriteAllText(args[1], "Passed. Verified both Ctrl keys, scroll gestures, model discovery, rewrite compatibility, startup, lens sizing, and Gemini streaming.");
                return 0;
            }
            catch (Exception error)
            {
                File.WriteAllText(args[1], error.ToString());
                return 1;
            }
        }

        private static async Task Verify()
        {
            const string executable = @"C:\Example Folder\Text Lens.exe";
            Check(StartupRegistration.BuildCommand(executable) == "\"C:\\Example Folder\\Text Lens.exe\" --startup",
                "Windows startup must quote the executable path and request tray-only launch.");
            VerifyRelaunch();
            VerifyShortcut();
            VerifyScrollGestures();
            VerifyLensSizing();
            VerifyRewriteLimits();
            const string original = "The source stays fixed.\nIt includes “quotes” and exact figures.";
            var handler = new MockGemini();
            using (var http = new HttpClient(handler))
            {
                var gemini = new Gemini(http);
                List<ModelChoice> models = await gemini.ListModels("test-key", CancellationToken.None);
                Check(handler.ModelPages == 2 && models.Count == 3, "Expected all Gemini pages, with duplicate and non-Gemini entries removed.");
                Check(models[0].Id == "gemini-a" && models[0].CanRewrite && models[0].OutputLimit == 8192,
                    "Expected the text model and its token limit.");
                Check(!models[1].CanRewrite && !models[2].CanRewrite, "Image and embedding models should be visible but unavailable for rewrites.");
                RewritePlan plan = await gemini.Assess("test-key", Gemini.DefaultModel, original, CancellationToken.None);
                Check(plan.Shortest == -2 && plan.MostDetailed == 1, "The assessment should set each direction independently.");
                var json = new JavaScriptSerializer();
                var assessment = (Dictionary<string, object>)json.DeserializeObject(handler.Assessment);
                var assessmentParts = RequestParts(assessment);
                Check(Object.Equals(((Dictionary<string, object>)assessmentParts[1])["text"], original), "The assessment must receive the exact source.");
                var config = (Dictionary<string, object>)assessment["generationConfig"];
                Check(Object.Equals(config["responseMimeType"], "application/json") && config.ContainsKey("responseJsonSchema"),
                    "The assessment must request structured output.");
                var chunks = new List<string>();
                await gemini.Stream("test-key", Gemini.DefaultModel, original, 1, 1, plan.At(1), chunks.Add, CancellationToken.None, models[0].OutputLimit);
                Check(chunks.Count == 2 && String.Concat(chunks) == "Shorter version.", "Expected visible chunks only.");
                await gemini.Stream("test-key", Gemini.DefaultModel, original, -1, -1, plan.At(-1), chunks.Add, CancellationToken.None);
                Check(handler.Requests.Count == 2, "Expected two Gemini requests.");
                for (int i = 0; i < handler.Requests.Count; i++)
                {
                    var request = (Dictionary<string, object>)json.DeserializeObject(handler.Requests[i]);
                    var parts = RequestParts(request);
                    string instructions = (string)((Dictionary<string, object>)parts[0])["text"];
                    Check(Object.Equals(((Dictionary<string, object>)parts[1])["text"], original), "Source must be exact.");
                    Check(instructions.Contains(i == 0 ? "count: 1" : "count: -1"), "Signed scroll count missing.");
                    Check(instructions.Contains(i == 0 ? "up (more detail)" : "down (more concise)"), "Direction missing.");
                    Check(instructions.Contains("Selected level: " + plan.At(i == 0 ? 1 : -1)), "The model-selected depth is missing.");
                    Check(instructions.StartsWith(i == 0
                        ? "Elaborate on the original passage with relevant details."
                        : "Summarize the original passage clearly and concisely.", StringComparison.Ordinal),
                        "The request should lead with an explicit rewrite instruction for the direction.");
                    if (i == 0)
                        Check(Object.Equals(((Dictionary<string, object>)request["generationConfig"])["maxOutputTokens"], 8192),
                            "The rewrite should honor the chosen model's output limit.");
                }
                using (var cancel = new CancellationTokenSource())
                {
                    try
                    {
                        await gemini.Stream("test-key", Gemini.DefaultModel, original, 1, 1, plan.At(1),
                            part => cancel.Cancel(), cancel.Token);
                        throw new Exception("Expected cancellation.");
                    }
                    catch (OperationCanceledException) { }
                }
                handler.Finish = "MAX_TOKENS";
                try
                {
                    await gemini.Stream("test-key", Gemini.DefaultModel, original, -1, -1, plan.At(-1), chunks.Add, CancellationToken.None);
                    throw new Exception("Expected incomplete generation error.");
                }
                catch (InvalidOperationException error)
                {
                    Check(error.Message.Contains("length limit"), "Expected a length limit message.");
                }
            }
        }

        private static void VerifyShortcut()
        {
            const int extra = 0x78;
            var pressed = new HashSet<int>();
            Check(!Native.ShortcutHeld(extra, 0, pressed.Contains), "Unmodified wheel input must pass through.");
            pressed.Add(Native.LeftControl);
            Check(Native.ShortcutHeld(extra, 0, pressed.Contains), "Left Ctrl should summon the lens.");
            Check(!Native.ShortcutHeld(extra, Native.LeftControl, pressed.Contains), "Releasing Left Ctrl should finish the gesture.");
            pressed.Add(Native.RightControl);
            Check(Native.ShortcutHeld(extra, Native.LeftControl, pressed.Contains), "Right Ctrl should keep the gesture active.");
            pressed.Remove(Native.LeftControl);
            Check(Native.ShortcutHeld(extra, 0, pressed.Contains), "Right Ctrl should also summon the lens.");
            Check(!Native.ShortcutHeld(Native.RightControl, Native.RightControl, pressed.Contains),
                "A redundant Ctrl binding should not keep a gesture active.");
            pressed.Add(extra);
            Check(Native.ShortcutHeld(extra, Native.RightControl, pressed.Contains), "A held custom modifier should keep the gesture active.");
        }

        private static IList RequestParts(Dictionary<string, object> request)
        {
            var contents = (IList)request["contents"];
            var parts = (IList)((Dictionary<string, object>)contents[0])["parts"];
            Check(contents.Count == 1 && parts.Count == 2, "Only control input and original source belong in the request.");
            return parts;
        }

        private static void VerifyRewriteLimits()
        {
            var simple = new RewritePlan(new Dictionary<string, object> { { "shorter", new string[0] }, { "longer", new string[0] } });
            Check(simple.Clamp(-100) == 0 && simple.Clamp(100) == 0, "Both limits can be the original.");
            var title = new RewritePlan(new Dictionary<string, object>
            {
                { "shorter", new string[0] },
                { "longer", new[] { "Explain its supporting context", " Explain its supporting context " } }
            });
            Check(title.Shortest == 0 && title.MostDetailed == 1, "A title can have context without room to compress. Duplicate levels must collapse.");
            var article = new RewritePlan(new Dictionary<string, object>
            {
                { "shorter", new[] { "Remove repetition", "Condense background", "Keep main points", "Give an overview", "Give a brief summary", "State one takeaway" } },
                { "longer", new string[0] }
            });
            Check(article.Clamp(-100) == -6 && article.Clamp(100) == 0, "An article can exceed the former compression cap.");
            Check(article.Clamp(article.Shortest + 1) == -5 && article.At(-6) == "State one takeaway",
                "Moving away from a limit resolves the next assessed level.");
            try
            {
                new RewritePlan(new Dictionary<string, object> { { "shorter", new string[0] } });
                throw new Exception("A missing direction must not be mistaken for an empty one.");
            }
            catch (InvalidOperationException) { }
        }

        private static void VerifyLensSizing()
        {
            Check(LensWindow.FitHeight(135, 600, 350, false) == 350, "Early chunks should not collapse an existing rewrite.");
            Check(LensWindow.FitHeight(410, 600, 350, false) == 410, "A longer rewrite should grow while streaming.");
            Check(LensWindow.FitHeight(135, 600, 350, true) == 135, "A complete short rewrite should shrink to fit.");
            Check(LensWindow.FitHeight(850, 600, 350, true) == 600, "Long rewrites stay within the scrollable panel limit.");
            Check(LensWindow.FitHeight(135, 260, 350, false) == 260, "Moving to a smaller screen should cap the current height.");
            Check(LensWindow.FitHeight(90, 100, 350, true) == 100, "A tiny work area should take priority over the panel minimum.");
        }

        private static void VerifyRelaunch()
        {
            string name = "Local\\TextLens.Test." + Guid.NewGuid();
            using (var running = Program.CreateActivationEvent(name))
            using (var relaunch = Program.CreateActivationEvent(name))
            {
                Check(!running.WaitOne(0), "The activation event should start idle.");
                relaunch.Set();
                Check(running.WaitOne(0), "Opening again should signal the running app.");
                Check(!running.WaitOne(0), "One relaunch should be handled once.");
            }
        }

        private static void VerifyScrollGestures()
        {
            var gesture = new ScrollGesture();
            var first = new Native.Point { X = 100, Y = 20 };
            var next = new Native.Point { X = 130, Y = 45 };
            IntPtr source = new IntPtr(1);
            Check(!gesture.Add(15, 100, first, source).HasValue, "Tiny wheel input starts a gesture without committing.");
            Check(!gesture.Add(120, 190, next, source).HasValue, "Adjacent input should be grouped.");
            Check(!gesture.Add(360, 430, next, source).HasValue, "A continuing scroll should keep its first source.");
            CompletedScroll completed = gesture.Finish().Value;
            Check(completed.Direction == 1 && completed.Point.X == first.X && completed.Foreground == source,
                "Several wheel ticks should produce one step at the original location.");
            Check(!gesture.Finish().HasValue, "Releasing the shortcut after a pause should not count twice.");

            gesture.Add(-30, 1000, first, source);
            Check(gesture.Add(30, 1300, next, source).Value.Direction == -1, "A 300 ms break should split gestures.");
            Check(gesture.Finish().Value.Direction == 1, "The next gesture should have its own direction.");
            gesture.Add(120, 2000, first, source);
            gesture.Add(-120, 2010, next, source);
            Check(!gesture.Finish().HasValue, "Balanced reversals should leave depth unchanged.");
            gesture.Add(120, 2200, first, source);
            gesture.Reset();
            Check(!gesture.Finish().HasValue, "Dismissal should discard an unfinished gesture.");
        }

        private static void Check(bool condition, string description)
        {
            if (!condition) throw new Exception(description);
        }

        private sealed class MockGemini : HttpMessageHandler
        {
            internal readonly List<string> Requests = new List<string>();
            internal string Finish = "STOP";
            internal string Assessment;
            internal int ModelPages;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Check(request.Headers.Contains("x-goog-api-key"), "Expected API authentication header.");
                if (request.Method == HttpMethod.Get)
                {
                    ModelPages++;
                    Check(request.RequestUri.AbsolutePath == "/v1beta/models" && !request.RequestUri.Query.Contains("test-key"),
                        "Expected the models endpoint and header-only credentials.");
                    string jsonPage;
                    if (ModelPages == 1)
                    {
                        jsonPage = "{\"models\":[{\"name\":\"models/gemini-a\",\"displayName\":\"Gemini A\",\"outputTokenLimit\":8192," +
                            "\"supportedGenerationMethods\":[\"generateContent\"]},{\"name\":\"models/gemini-a-image\"," +
                            "\"supportedGenerationMethods\":[\"generateContent\"]}],\"nextPageToken\":\"second+page\"}";
                    }
                    else
                    {
                        Check(request.RequestUri.Query.EndsWith("pageToken=second%2Bpage"), "Expected the encoded continuation token.");
                        jsonPage = "{\"models\":[{\"name\":\"models/gemini-a\"},{\"name\":\"models/gemini-embedding-1\"," +
                            "\"supportedGenerationMethods\":[\"embedContent\"]},{\"name\":\"models/gemma-4\"}]}";
                    }
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(jsonPage, Encoding.UTF8, "application/json")
                    };
                }
                string payload = await request.Content.ReadAsStringAsync();
                if (request.RequestUri.AbsoluteUri.EndsWith(":generateContent"))
                {
                    Assessment = payload;
                    var json = new JavaScriptSerializer();
                    string response = json.Serialize(new
                    {
                        candidates = new[] { new { finishReason = "STOP", content = new
                        {
                            parts = new[] { new { text = "{\"shorter\":[\"Keep the facts\",\"State the takeaway\"],\"longer\":[\"Explain the qualifications\"]}" } }
                        } } }
                    });
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(response, Encoding.UTF8, "application/json")
                    };
                }
                Check(request.RequestUri.AbsoluteUri.EndsWith(":streamGenerateContent?alt=sse"), "Expected streaming endpoint.");
                Requests.Add(payload);
                string events = ": keepalive\n\n" +
                    "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"internal\",\"thought\":true},{\"text\":\"Shorter \"}]}}]}\n\n" +
                    "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"version.\"}]},\"finishReason\":\"" + Finish + "\"}]}\n\n";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(events, Encoding.UTF8, "text/event-stream")
                };
            }
        }
    }
}
