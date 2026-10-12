/** The chapter part of the header: the chapter title, or nothing when it only repeats the video title before it. */
export function chapterLabel(videoTitle: string, chapterTitle: string): string {
  return chapterTitle === videoTitle ? '' : chapterTitle;
}
