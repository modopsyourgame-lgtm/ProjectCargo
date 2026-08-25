#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ProjectCargo.Combat
{
    /// <summary>
    /// 창 있는 에디터에서만 돌 수 있는 검사의 도장.
    ///
    /// 배치에서는 Input System이 재생용 이벤트를 처리하지 않는다. 가상 키·클릭을 큐에 넣어도
    /// 아무도 안 돌려서 게임 코드에 닿지 않는다 — 손으로 InputSystem.Update()를 부르면
    /// isPressed는 서지만 게임이 읽는 wasPressedThisFrame은 끝까지 False다.
    /// 같은 검사가 배치에서 실패 4건, 창에서 실패 0건으로 갈렸다.
    ///
    /// 그래서 배치에서는 건너뛴다. 그런데 건너뛰기만 하면 아무도 창에서 안 돌리는 순간
    /// 다시 잠든다 — 진입점 없이 여섯이 잠들어 있던 그 병이다.
    ///
    /// 도장이 그걸 막는다. 창에서 돌면 그 검사가 닿는 파일들의 해시를 찍고, 빠른 쪽이
    /// 대조한다. 도장이 없거나 그 파일이 도장 이후에 바뀌었으면 실패로 알린다.
    /// "안 재 봤다"가 화면에서 통과와 구별되게 하는 것이 전부다.
    /// </summary>
    public static class PlayCheckStamp
    {
        public static string PathFor(string checkName) => $"Logs/playcheck-{checkName}.txt";

        /// <summary>
        /// 도장을 찍는다. <b>실패해도 찍는다.</b>
        ///
        /// 도장이 답하는 것은 "괜찮았는가"가 아니라 "지금 이 내용으로 재 봤는가"이다.
        /// 실패하면 안 찍게 하면, 알고 남겨 둔 실패 하나가 도장을 영영 막고 빠른 쪽까지
        /// "안 재 봤다"로 빨개진다 — 진짜로 안 잰 것과 알고 남긴 것이 구별되지 않는다.
        /// 대신 실패를 도장에 적어 두고 빠른 쪽이 그걸 그대로 물고 나온다.
        /// </summary>
        public static void Write(string checkName, string[] watched, int verdicts, int failures)
        {
            var text = new StringBuilder();
            text.Append(Current(watched)).Append('\n');

            text.Append("\n--- 잰 내용 (대조에는 쓰지 않는다) ---\n");
            text.Append($"잰 시각 {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
            text.Append($"판정 {verdicts}줄 / 실패 {failures}건\n");

            string path = PathFor(checkName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        /// <summary>도장이 지금 코드와 맞는지. 어긋나면 어느 파일인지까지 댄다.</summary>
        public static bool Matches(string checkName, string[] watched, out string detail)
        {
            string path = PathFor(checkName);
            if (!File.Exists(path))
            {
                detail = "창 있는 에디터에서 아직 한 번도 돌리지 않았다";
                return false;
            }

            string stamped = Head(File.ReadAllText(path));
            if (stamped == Current(watched).Trim())
            {
                detail = string.Empty;
                return true;
            }

            // "뭔가 바뀌었다"만으로는 되짚을 수 없다. 이름을 댄다.
            var old = new Dictionary<string, string>();
            foreach (string line in stamped.Split('\n'))
            {
                int space = line.LastIndexOf(' ');
                if (space > 0)
                {
                    old[line.Substring(0, space)] = line.Substring(space + 1);
                }
            }

            var changed = new List<string>();
            foreach (string file in watched)
            {
                if (!old.TryGetValue(file, out string was) || was != Hash(file))
                {
                    changed.Add(Path.GetFileName(file));
                }
            }

            detail = changed.Count > 0
                ? $"도장 이후 바뀐 파일 {changed.Count}개 [{string.Join(", ", changed)}]"
                : "도장 목록 자체가 바뀌었다";
            return false;
        }

        /// <summary>도장을 찍을 때 실패가 몇 건이었는지. 도장이 없으면 -1.</summary>
        public static int StampedFailures(string checkName)
        {
            string path = PathFor(checkName);
            if (!File.Exists(path))
            {
                return -1;
            }

            foreach (string line in File.ReadAllText(path).Replace("\r\n", "\n").Split('\n'))
            {
                int at = line.IndexOf("실패 ", StringComparison.Ordinal);
                if (at < 0 || !line.StartsWith("판정 ", StringComparison.Ordinal))
                {
                    continue;
                }

                string tail = line.Substring(at + 3).Replace("건", string.Empty).Trim();
                if (int.TryParse(tail, out int failures))
                {
                    return failures;
                }
            }

            return -1;
        }

        /// <summary>도장의 "잰 내용" 부분. 사람 눈앞에 그대로 둔다.</summary>
        public static string Notes(string checkName)
        {
            string path = PathFor(checkName);
            if (!File.Exists(path))
            {
                return "도장 없음";
            }

            string whole = File.ReadAllText(path).Replace("\r\n", "\n");
            int cut = whole.IndexOf("잰 시각", StringComparison.Ordinal);
            return cut >= 0 ? whole.Substring(cut).Trim().Replace("\n", " / ") : "읽지 못함";
        }

        /// <summary>대조에 쓰는 부분. 파일마다 해시 한 줄이다.</summary>
        private static string Current(string[] watched)
        {
            var lines = new List<string>();
            foreach (string file in watched)
            {
                lines.Add($"{file} {Hash(file)}");
            }

            return string.Join("\n", lines);
        }

        private static string Head(string whole)
        {
            whole = whole.Replace("\r\n", "\n");
            int cut = whole.IndexOf("\n---", StringComparison.Ordinal);
            return (cut >= 0 ? whole.Substring(0, cut) : whole).Trim();
        }

        private static string Hash(string path)
        {
            if (!File.Exists(path))
            {
                return "없음";
            }

            using (var sha = SHA1.Create())
            {
                byte[] bytes = sha.ComputeHash(File.ReadAllBytes(path));
                var text = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes)
                {
                    text.Append(b.ToString("x2"));
                }

                return text.ToString();
            }
        }
    }
}
#endif
