def isPalindrome(text):
    letters = text.replace(" ", "").lower()
    return letters == letters[::-1]
