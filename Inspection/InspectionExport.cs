using System.IO.Compression;
using System.Windows;
using System.Windows.Media.Imaging;

namespace MyMuse;

internal static class InspectionExport
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    internal static string Source(Recipe p)
    {
        p.Validate(true);
        return $$"""
            // MyMuse | OpenCV {{InspectionEngine.OpenCvVersion}} | C++17
            // Build with CMake. Run from the extracted directory, or pass input and reference image paths.
            // Use a pre-cropped, aligned ROI. All coordinates are relative to its top left.
            {{InspectionEngine.Resource("inspection.hpp")}}

            mymuse::Result inspectImage(const cv::Mat& roi, const cv::Mat& reference = {}) {
                const mymuse::Recipe config{mymuse::Mode::{{p.Mode}}, {{p.Threshold}}, {{p.Radius}}, {{p.MinArea}}, {{p.MaxArea}}, {{p.CloseRadius}}, {{p.OpenRadius}}};
                return mymuse::inspect(roi, reference, config);
            }

            #ifndef MYMUSE_NO_MAIN
            #include <opencv2/imgcodecs.hpp>
            #include <iostream>
            int main(int argc, char** argv) try {
                const auto src = cv::imread(argc > 1 ? argv[1] : "input.png", cv::IMREAD_COLOR);
                cv::Mat reference;
                {{(p.Mode == InspectMode.Reference ? "reference = cv::imread(argc > 2 ? argv[2] : \"reference.png\", cv::IMREAD_COLOR);" : "// No reference needed.")}}
                auto result = inspectImage(src, reference);
                cv::Mat marked = src.clone();
                marked.setTo(cv::Scalar(0,0,255), result.mask);
                std::cout << "x,y,width,height,pixels\n";
                for (const auto& r : result.regions) {
                    std::cout << r.x << ',' << r.y << ',' << r.width << ',' << r.height << ',' << r.pixels << '\n';
                    cv::rectangle(marked, cv::Rect(r.x,r.y,r.width,r.height), cv::Scalar(40,202,255), 1);
                }
                return cv::imwrite("cpp-mask.png", result.mask) && cv::imwrite("cpp-result.png", marked) ? 0 : 2;
            } catch (const std::exception& e) {
                std::cerr << e.what() << '\n';
                return 1;
            }
            #endif
            """;
    }

    static readonly string CMake = $$"""
        cmake_minimum_required(VERSION 3.15)
        project(MyMuseInspection LANGUAGES CXX)
        find_package(OpenCV {{InspectionEngine.OpenCvVersion}} REQUIRED COMPONENTS core geometry imgproc imgcodecs)
        add_executable(inspect inspection.cpp)
        target_compile_features(inspect PRIVATE cxx_std_17)
        if(MSVC)
          target_compile_options(inspect PRIVATE /utf-8)
          if(NOT OpenCV_SHARED AND NOT DEFINED CMAKE_MSVC_RUNTIME_LIBRARY)
            set_property(TARGET inspect PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
          endif()
        endif()
        target_include_directories(inspect PRIVATE ${OpenCV_INCLUDE_DIRS})
        target_link_libraries(inspect PRIVATE ${OpenCV_LIBS})
        """;

    internal static void Write(Stream output, InspectionFrame frame, InspectionFrame? reference, Int32Rect roi,
        InspectionGoal goal, InspectionRun run)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
        void Text(string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.WriteLine(content);
        }
        void Image(string name, BitmapSource bitmap)
        {
            using var entry = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
            using var buffer = new MemoryStream();
            InspectionFrame.SavePng(buffer, bitmap);
            buffer.WriteTo(entry);
        }
        var result = run.Best.Result;
        Text("inspection.cpp", Source(result.Recipe));
        Text("CMakeLists.txt", CMake);
        Text("recipe.json", JsonSerializer.Serialize(result.Recipe, Json));
        Text("report.json", JsonSerializer.Serialize(new
        {
            openCvVersion = InspectionEngine.OpenCvVersion,
            roi = new { roi.X, roi.Y, roi.Width, roi.Height },
            goal, run.Trials, run.SelectedTrial,
            initial = run.Initial.Result.Recipe, selected = result.Recipe,
            before = run.Initial.Summary(goal), after = run.Best.Summary(goal)
        }, Json));
        Text("trials.txt", string.Join("\n", run.History));
        Text("regions.csv", "id,roi_x,roi_y,image_x,image_y,width,height,pixels\n" +
            string.Join("\n", result.Regions.Select((r, i) =>
                $"{i + 1},{r.X},{r.Y},{r.X + roi.X},{r.Y + roi.Y},{r.Width},{r.Height},{r.Pixels}")));
        Image("input.png", frame.Bitmap());
        if (reference != null) Image("reference.png", reference.Bitmap());
        Image("before.png", frame.Overlay(run.Initial.Result));
        Image("result.png", frame.Overlay(result));
        Image("mask.png", frame.Bitmap(result.Mask, true));
    }
}
