
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using ImageMagick;

namespace BH_PhonePhotoManager
{
    internal class Program
    {
        static void Main(string[] args)
        {
            // 한글 깨짐 방지
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;

            string basePath =
                Path.GetDirectoryName(Environment.ProcessPath)
                ?? AppDomain.CurrentDomain.BaseDirectory;

            string[] sourceFolders = { "사진", "동영상" };

            // 필수 폴더 확인
            foreach (string folder in sourceFolders)
            {
                string path = Path.Combine(basePath, folder);

                if (!Directory.Exists(path))
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[경고] '{folder}' 폴더가 존재하지 않습니다.");
                    Console.ResetColor();

                    WaitForExit();
                    return;
                }
            }

            // 작업 시작 여부 확인
            Console.Clear();

            Console.WriteLine("==============================================");
            Console.WriteLine("          BH Phone Photo Manager");
            Console.WriteLine("==============================================");
            Console.WriteLine();

            Console.WriteLine("다음 작업을 진행합니다.");
            Console.WriteLine();

            Console.WriteLine("  1. 사진 폴더 파일 이동");
            Console.WriteLine("  2. 동영상 폴더 파일 이동");
            Console.WriteLine("  3. 파일명에서 날짜 추출");
            Console.WriteLine("  4. 날짜별 폴더 생성");
            Console.WriteLine("  5. 동일 파일명 존재 시 번호 추가");
            Console.WriteLine("  6. HEIC 파일을 JPG로 변환");
            Console.WriteLine("  7. 원본 HEIC 파일은 heic 폴더로 이동");
            Console.WriteLine("  8. HEIC 병렬 변환 (최대 2개)");
            Console.WriteLine();

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("주의! 작업 후 원본 파일은 이동되어 사라집니다.");
            Console.ResetColor();

            Console.WriteLine($"실행 파일 경로 : {Environment.ProcessPath}");
            Console.WriteLine($"기준 폴더 경로 : {basePath}");
            Console.WriteLine($"사진 폴더 존재 : {Directory.Exists(Path.Combine(basePath, "사진"))}");
            Console.WriteLine($"동영상 폴더 존재 : {Directory.Exists(Path.Combine(basePath, "동영상"))}");

            Console.WriteLine();
            Console.Write("작업을 시작하시겠습니까? (Y/N) : ");

            while (true)
            {
                ConsoleKeyInfo key = Console.ReadKey(true);

                if (key.Key == ConsoleKey.Y)
                {
                    Console.WriteLine("Y");
                    break;
                }
                else if (key.Key == ConsoleKey.N)
                {
                    Console.WriteLine("N");
                    Console.WriteLine();
                    Console.WriteLine("작업을 취소했습니다.");

                    WaitForExit();
                    return;
                }
            }

            // 결과 폴더 생성
            string remakeFolderName =
                $"remake_{DateTime.Now:yyMMdd_HHmmss}";

            string remakePath =
                Path.Combine(basePath, remakeFolderName);

            Directory.CreateDirectory(remakePath);

            // 대상 파일 수집 (하위 폴더 제외)
            var files = sourceFolders
                .SelectMany(folder =>
                    Directory.GetFiles(
                        Path.Combine(basePath, folder),
                        "*",
                        SearchOption.TopDirectoryOnly))
                .ToArray();

            int totalCount = files.Length;
            int processedCount = 0;
            int successCount = 0;
            int failedCount = 0;
            int heicCount = 0;

            // 날짜 파일명 규칙
            // yyyyMMdd 또는 yyyy_MM_dd
            Regex dateRegex = new Regex(
                @"^(?<date>\d{8}|\d{4}_\d{2}_\d{2})");

            // 병렬 작업 설정
            int maxParallelism = Math.Min(
                2,
                Math.Max(1, Environment.ProcessorCount));

            // 공유 변수 보호
            object progressLock = new object();
            object fileLock = new object();

            // 진행 화면 초기화
            InitializeProgressScreen(totalCount);

            Console.WriteLine();

            // ==================================
            // 병렬 파일 처리
            // ==================================

            Parallel.ForEach(
                files,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = maxParallelism
                },
                file =>
                {
                    string fileName = Path.GetFileName(file);

                    int current = Interlocked.Increment(
                        ref processedCount);

                    try
                    {
                        Match match = dateRegex.Match(fileName);

                        if (!match.Success)
                        {
                            lock (progressLock)
                            {
                                failedCount++;

                                ShowProgress(
                                    current,
                                    totalCount,
                                    successCount,
                                    failedCount,
                                    heicCount,
                                    fileName,
                                    "날짜 규칙 오류");
                            }

                            return;
                        }

                        string dateText = match.Groups["date"].Value;
                        string normalizedDate = dateText.Replace("_", "");

                        // 날짜 유효성 검사
                        if (!DateTime.TryParseExact(
                            normalizedDate,
                            "yyyyMMdd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out DateTime fileDate))
                        {
                            lock (progressLock)
                            {
                                failedCount++;

                                ShowProgress(
                                    current,
                                    totalCount,
                                    successCount,
                                    failedCount,
                                    heicCount,
                                    fileName,
                                    "잘못된 날짜");
                            }

                            return;
                        }

                        // 연도 및 날짜 폴더 생성
                        string yearFolder = fileDate.ToString("yyyy");

                        string dateFolder =
                            fileDate.ToString("yyMMdd") +
                            "-" +
                            fileDate.ToString("yyMMdd") +
                            "_";

                        string destinationFolder = Path.Combine(
                            remakePath,
                            yearFolder,
                            dateFolder);

                        Directory.CreateDirectory(destinationFolder);

                        // HEIC 파일 여부 확인
                        bool isHeic = string.Equals(
                            Path.GetExtension(file),
                            ".heic",
                            StringComparison.OrdinalIgnoreCase);

                        if (isHeic)
                        {
                            // ==================================
                            // HEIC -> JPG 변환
                            // ==================================

                            string jpgFileName =
                                Path.GetFileNameWithoutExtension(fileName)
                                + ".jpg";

                            string destinationFile;

                            // JPG 파일명 예약
                            lock (fileLock)
                            {
                                destinationFile = GetUniqueFilePath(
                                    destinationFolder,
                                    jpgFileName);

                                using (File.Create(destinationFile))
                                {
                                }
                            }

                            try
                            {
                                // HEIC -> JPG 변환
                                using (var image = new MagickImage(file))
                                {
                                    image.Format = MagickFormat.Jpeg;
                                    image.Quality = 90;

                                    image.Write(destinationFile);
                                }

                                // 원본 HEIC 이동
                                string sourceFolder =
                                    Path.GetDirectoryName(file);

                                string heicFolder = Path.Combine(
                                    sourceFolder,
                                    "heic");

                                Directory.CreateDirectory(heicFolder);

                                lock (fileLock)
                                {
                                    string heicDestination =
                                        GetUniqueFilePath(
                                            heicFolder,
                                            fileName);

                                    File.Move(file, heicDestination);
                                }

                                lock (progressLock)
                                {
                                    successCount++;
                                    heicCount++;

                                    ShowProgress(
                                        current,
                                        totalCount,
                                        successCount,
                                        failedCount,
                                        heicCount,
                                        jpgFileName,
                                        "HEIC 변환 및 이동 완료");
                                }
                            }
                            catch
                            {
                                // 변환 실패 시 불완전한 JPG 삭제
                                if (File.Exists(destinationFile))
                                {
                                    File.Delete(destinationFile);
                                }

                                throw;
                            }
                        }
                        else
                        {
                            // ==================================
                            // 일반 파일 이동
                            // ==================================

                            string destinationFile;

                            lock (fileLock)
                            {
                                destinationFile = GetUniqueFilePath(
                                    destinationFolder,
                                    fileName);

                                File.Move(file, destinationFile);
                            }

                            lock (progressLock)
                            {
                                successCount++;

                                ShowProgress(
                                    current,
                                    totalCount,
                                    successCount,
                                    failedCount,
                                    heicCount,
                                    fileName,
                                    "이동 완료");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (progressLock)
                        {
                            failedCount++;

                            ShowProgress(
                                current,
                                totalCount,
                                successCount,
                                failedCount,
                                heicCount,
                                fileName,
                                "처리 실패: " + ex.Message);
                        }
                    }
                });

            // ==================================
            // 최종 결과 화면
            // ==================================

            ShowFinalResult(
                totalCount,
                successCount,
                failedCount,
                heicCount,
                remakePath);

            WaitForExit();
        }

        // 중복 파일명 처리
        static string GetUniqueFilePath(
            string folder,
            string fileName)
        {
            string destinationFile = Path.Combine(
                folder,
                fileName);

            string fileNameWithoutExtension =
                Path.GetFileNameWithoutExtension(fileName);

            string extension =
                Path.GetExtension(fileName);

            int duplicateCount = 1;

            while (File.Exists(destinationFile))
            {
                string newFileName =
                    $"{fileNameWithoutExtension}_({duplicateCount}){extension}";

                destinationFile = Path.Combine(
                    folder,
                    newFileName);

                duplicateCount++;
            }

            return destinationFile;
        }

        // 진행 화면 초기화
        static void InitializeProgressScreen(int total)
        {
            Console.Clear();

            Console.WriteLine("==============================================");
            Console.WriteLine("          BH Phone Photo Manager");
            Console.WriteLine("==============================================");
            Console.WriteLine();

            Console.WriteLine($"전체 파일   : {total}개");
            Console.WriteLine("처리 완료   : 0개");
            Console.WriteLine("이동 성공   : 0개");
            Console.WriteLine("처리 실패   : 0개");
            Console.WriteLine("HEIC 변환   : 0개");
            Console.WriteLine();

            Console.WriteLine("진행률");
            Console.WriteLine("[                              ] 0.00%");
            Console.WriteLine();

            Console.WriteLine("현재 처리 파일");
            Console.WriteLine();

            Console.WriteLine("==============================================");
            Console.WriteLine("처리 상태");
            Console.WriteLine("==============================================");
        }

        // 지정한 콘솔 행만 갱신
        static void WriteAt(
            int row,
            string value,
            ConsoleColor color = ConsoleColor.Gray)
        {
            if (row >= Console.WindowHeight ||
                Console.WindowWidth < 2)
            {
                return;
            }

            int width = Console.WindowWidth - 1;

            if (value.Length > width)
                value = value.Substring(0, width);

            Console.SetCursorPosition(0, row);

            Console.ForegroundColor = color;
            Console.Write(value.PadRight(width));
            Console.ResetColor();
        }

        // 진행률 표시
        static void ShowProgress(
            int current,
            int total,
            int success,
            int failed,
            int heicCount,
            string fileName,
            string status)
        {
            int barWidth = 30;

            double percent = total == 0
                ? 100
                : (double)current / total * 100;

            int filled = total == 0
                ? barWidth
                : (int)(barWidth * current / total);

            string bar =
                new string('█', filled) +
                new string('░', barWidth - filled);

            // 통계
            WriteAt(3, $"전체 파일   : {total}개");
            WriteAt(4, $"처리 완료   : {current}개");
            WriteAt(5, $"이동 성공   : {success}개", ConsoleColor.Green);
            WriteAt(6, $"처리 실패   : {failed}개", ConsoleColor.Red);
            WriteAt(7, $"HEIC 변환   : {heicCount}개", ConsoleColor.Cyan);

            // 진행률
            WriteAt(
                9,
                $"[{bar}] {percent,6:F2}%",
                ConsoleColor.Cyan);

            // 현재 파일
            WriteAt(12, fileName);

            // 처리 상태
            ConsoleColor statusColor =
                status.Contains("완료")
                    ? ConsoleColor.Green
                    : ConsoleColor.Red;

            WriteAt(15, $"[{status}]", statusColor);
        }

        // 최종 결과
        static void ShowFinalResult(
            int total,
            int success,
            int failed,
            int heicCount,
            string remakePath)
        {
            Console.Clear();

            Console.WriteLine("==============================================");
            Console.WriteLine("          BH Phone Photo Manager");
            Console.WriteLine("==============================================");
            Console.WriteLine();
            Console.WriteLine("                 작업 완료");
            Console.WriteLine();
            Console.WriteLine($"전체 파일 : {total}개");

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"이동 성공 : {success}개");
            Console.ResetColor();

            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"처리 실패 : {failed}개");
            Console.ResetColor();

            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine($"HEIC 변환 : {heicCount}개");
            Console.ResetColor();

            Console.WriteLine();
            Console.WriteLine("결과 경로");
            Console.WriteLine(remakePath);

            Console.WriteLine();
            Console.WriteLine("==============================================");
        }

        // Q 입력 시 종료
        static void WaitForExit()
        {
            Console.WriteLine();
            Console.WriteLine("종료하려면 Q 키를 누르세요.");

            while (Console.ReadKey(true).Key != ConsoleKey.Q)
            {
            }
        }
    }
}
