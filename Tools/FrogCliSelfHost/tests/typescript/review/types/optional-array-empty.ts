interface Post { title: string; tags?: string[] }
const post: Post = { title: "t", tags: [] };
console.log(post.title, post.tags?.length);
