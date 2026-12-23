// MyMuse inspection core, C++17 and OpenCV 5.0.0. Input is an 8-bit ROI.
#include <opencv2/core.hpp>
#include <opencv2/geometry/2d.hpp>
#include <opencv2/imgproc.hpp>
#include <algorithm>
#include <cmath>
#include <stdexcept>
#include <vector>

namespace mymuse {
enum class Mode { Local, Dark, Bright, Reference, Below, Above, Scratch, SplitBelow, SplitAbove };
struct Recipe {
    Mode mode;
    int threshold, radius, minArea, maxArea, closeRadius, openRadius;
};
struct Region { int x, y, width, height, pixels; };
struct Result { cv::Mat mask; std::vector<Region> regions; };

inline cv::Mat gray(const cv::Mat& input) {
    if (input.type() == CV_8UC1) return input;
    if (input.type() != CV_8UC3 && input.type() != CV_8UC4)
        throw std::invalid_argument("Expected 8-bit gray, BGR or BGRA pixels");
    cv::Mat out;
    cv::cvtColor(input, out, cv::COLOR_BGR2GRAY);
    return out;
}

// White and black top hats reject slowly varying illumination.
inline cv::Mat response(const cv::Mat& src, const cv::Mat& reference, Mode mode, int radius) {
    cv::Mat signal;
    if (mode == Mode::Reference) {
        if (reference.empty() || src.size() != reference.size())
            throw std::invalid_argument("Expected an aligned reference of the same size");
        cv::absdiff(src, reference, signal);
    } else if (mode == Mode::Below || mode == Mode::Above || mode == Mode::SplitBelow || mode == Mode::SplitAbove) {
        signal = src;
    } else {
        const int side = radius * 2 + 1;
        const auto kernel = cv::getStructuringElement(cv::MORPH_RECT, {side, side});
        // Both morphology passes need real border samples. Otherwise a single
        // near-corner dark pixel can turn the whole corner into a bright defect.
        cv::Mat padded;
        const int pad = 2 * radius;
        cv::copyMakeBorder(src, padded, pad, pad, pad, pad, cv::BORDER_REPLICATE | cv::BORDER_ISOLATED);
        if (mode == Mode::Dark || mode == Mode::Bright) {
            cv::morphologyEx(padded, signal, mode == Mode::Dark ? cv::MORPH_BLACKHAT : cv::MORPH_TOPHAT, kernel);
        } else {
            cv::Mat dark, bright;
            cv::morphologyEx(padded, dark, cv::MORPH_BLACKHAT, kernel);
            cv::morphologyEx(padded, bright, cv::MORPH_TOPHAT, kernel);
            cv::max(dark, bright, signal);
        }
        signal = signal(cv::Rect(pad, pad, src.cols, src.rows));
    }
    return signal;
}

inline void validate(const Recipe& p) {
    if (int(p.mode) < 0 || int(p.mode) > 8 || p.threshold < 1 || p.threshold > 254 ||
        p.radius < 1 || p.radius > 63 || p.minArea < 1 || p.minArea > 25000000 ||
        p.maxArea < 0 || p.maxArea > 25000000 || (p.maxArea && p.maxArea < p.minArea) ||
        p.closeRadius < 0 || p.closeRadius > 6 || p.openRadius < 0 || p.openRadius > 12)
        throw std::invalid_argument("Invalid inspection parameters");
}

// Split touching round objects at the bisectors of their distance peaks.
// Fill holes for seed detection only, keeping the original mask for measurement.
inline void splitRound(cv::Mat& binary, int radius) {
    cv::Mat solid, dist, peaks, owners, components;
    cv::copyMakeBorder(binary, solid, 1, 1, 1, 1, cv::BORDER_CONSTANT, 0);
    cv::floodFill(solid, {0,0}, 128);
    solid = solid != 128;
    cv::distanceTransform(solid, dist, cv::DIST_L2, 5);
    dist = dist(cv::Rect(1,1,binary.cols,binary.rows));
    solid = solid(cv::Rect(1,1,binary.cols,binary.rows));
    int d = 2 * radius + 1;
    cv::dilate(dist, peaks, cv::getStructuringElement(cv::MORPH_RECT, {d,d}));
    cv::Mat seeds = (dist >= peaks) & (dist >= radius);
    peaks.release();
    dist.release();
    if (cv::countNonZero(seeds) < 2) return;
    cv::distanceTransform(~seeds, dist, owners, cv::DIST_L2, 5, cv::DIST_LABEL_CCOMP);
    dist.release();
    cv::connectedComponents(solid, components);
    double maxId;
    cv::minMaxLoc(owners, nullptr, &maxId);
    if (maxId > 300000) throw std::length_error("Too many seeds");
    std::vector<int> parent(int(maxId) + 1, 0);
    for (int y = 0; y < binary.rows; ++y)
        for (int x = 0; x < binary.cols; ++x)
            if (seeds.at<unsigned char>(y,x)) parent[owners.at<int>(y,x)] = components.at<int>(y,x);
    for (int y = 0; y < binary.rows; ++y) {
        for (int x = 0; x < binary.cols; ++x) {
            auto& value = binary.at<unsigned char>(y,x);
            if (!value) continue;
            const int a = owners.at<int>(y,x);
            if (parent[a] != components.at<int>(y,x)) continue;
            auto cut = [&](int b) { return a != b && parent[a] == parent[b]; };
            if (x && cut(owners.at<int>(y,x-1))) value = 0;
            if (y) for (int i = std::max(0, x-1); i <= std::min(binary.cols-1, x+1); ++i)
                if (cut(owners.at<int>(y-1,i))) value = 0;
        }
    }
}

inline Result segment(const cv::Mat& signal, const Recipe& p) {
    cv::Mat binary, labels;
    cv::threshold(signal, binary, p.threshold, 255,
        p.mode == Mode::Below || p.mode == Mode::SplitBelow ? cv::THRESH_BINARY_INV : cv::THRESH_BINARY);
    if (p.openRadius) {
        int side = 2 * p.openRadius + 1;
        cv::morphologyEx(binary, binary, cv::MORPH_OPEN,
            cv::getStructuringElement(cv::MORPH_ELLIPSE, {side, side}));
    }
    if (p.closeRadius) {
        int side = 2 * p.closeRadius + 1;
        cv::morphologyEx(binary, binary, cv::MORPH_CLOSE,
            cv::getStructuringElement(cv::MORPH_ELLIPSE, {side, side}));
    }
    if (p.mode == Mode::SplitBelow || p.mode == Mode::SplitAbove) splitRound(binary, p.radius);
    const int count = cv::connectedComponents(binary, labels, 8, CV_32S);
    if (count > 300000) throw std::length_error("Too many raw components");
    struct Stats {
        int left = 20000, top = 20000, right = 0, bottom = 0, n = 0;
        double x = 0, y = 0, xx = 0, yy = 0, xy = 0;
        // Principal axis ratio, including diagonal scratches.
        bool elongated() const {
            const double a = xx / n - (x / n) * (x / n);
            const double b = yy / n - (y / n) * (y / n);
            const double c = xy / n - (x / n) * (y / n);
            const double delta = std::hypot(a - b, 2 * c);
            return a + b + delta >= 9 * std::max(0.5, a + b - delta);
        }
    };
    std::vector<Stats> stats(count);
    for (int y = 0; y < labels.rows; ++y) {
        const int* row = labels.ptr<int>(y);
        for (int x = 0; x < labels.cols; ++x) {
            if (!row[x]) continue;
            auto& s = stats[row[x]];
            s.left = std::min(x, s.left); s.top = std::min(y, s.top);
            s.right = std::max(x, s.right); s.bottom = y; ++s.n;
            if (p.mode == Mode::Scratch) {
                s.x += x; s.y += y; s.xx += x*x; s.yy += y*y; s.xy += x*y;
            }
        }
    }
    Result result{binary, {}};
    std::vector<unsigned char> keep(count, 0);
    for (int i = 1; i < count; ++i) {
        const auto& s = stats[i];
        if (s.n < p.minArea || (p.maxArea && s.n > p.maxArea)) continue;
        if (p.mode == Mode::Scratch && !s.elongated()) continue;
        if (result.regions.size() == 8192) throw std::length_error("Too many detections");
        keep[i] = 255;
        result.regions.push_back({s.left, s.top, s.right-s.left+1, s.bottom-s.top+1, s.n});
    }
    for (int y = 0; y < labels.rows; ++y) {
        const int* row = labels.ptr<int>(y);
        auto* dst = binary.ptr<unsigned char>(y);
        for (int x = 0; x < labels.cols; ++x) dst[x] = keep[row[x]];
    }
    return result;
}

inline Result inspect(const cv::Mat& input, const cv::Mat& reference, const Recipe& p) {
    validate(p);
    if (input.empty() || input.cols > 20000 || input.rows > 20000 || input.total() > 25000000)
        throw std::invalid_argument("Invalid ROI size");
    return segment(response(gray(input), gray(reference), p.mode, p.radius), p);
}
} // namespace mymuse
